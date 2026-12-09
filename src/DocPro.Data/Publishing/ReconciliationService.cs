using System.Globalization;
using System.Text;
using DocPro.Data.Cataloguing;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

public sealed class ReconciliationService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IPublishingTargetResolver publishingTargetResolver,
    TimeProvider timeProvider) : IReconciliationService
{
    /// <summary>
    /// One HTTP call per record, so a full catalogue is not something to attempt in a single pass.
    /// Each run walks this many and leaves a cursor for the next.
    /// </summary>
    private const int MaxDocumentsPerRun = 500;

    /// <summary>Keeps <see cref="ReconciliationRun.Findings"/> inside its column when a whole window drifts at once.</summary>
    private const int MaxFindingLines = 100;

    public async Task<ReconciliationRun?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ReconciliationRuns.AsNoTracking().OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<ReconciliationRun?> RunAsync(string? triggeredBy, CancellationToken cancellationToken = default)
    {
        var target = await publishingTargetResolver.GetActiveAsync(cancellationToken);
        if (target is null)
            return null;

        // One context for the whole run: the ReconciliationRun row is written up front and updated
        // again at the end, so it has to stay tracked across the loop.
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var cursor = await db.ReconciliationRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .Select(r => r.LastCheckedDocumentId)
            .FirstOrDefaultAsync(cancellationToken);

        var run = new ReconciliationRun
        {
            StartedAt = timeProvider.GetUtcNow(),
            TriggeredBy = triggeredBy,
            LastCheckedDocumentId = cursor,
        };

        // Saved up front so a run that dies halfway leaves evidence it started — CompletedAt stays
        // null, which is how the admin page tells "still running or crashed" from "all clear".
        db.ReconciliationRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        var candidates = await db.Documents
            .AsNoTracking()
            .Where(d => d.Sync.State == SyncState.Synced && d.Sync.ExternalItemId != null && d.Id > cursor)
            .OrderBy(d => d.Id)
            .Select(d => new { d.Id, d.Title, d.Sync.ExternalItemId })
            .Take(MaxDocumentsPerRun)
            .ToListAsync(cancellationToken);

        var findings = new FindingLog();
        foreach (var candidate in candidates)
        {
            var result = await target.ItemExistsAsync(candidate.ExternalItemId!, cancellationToken);
            run.CheckedCount++;
            Record(run, findings, candidate.Id, candidate.Title, candidate.ExternalItemId!, result);
        }

        // Fewer than a full window means we reached the end of the catalogue; wrap so the next run
        // starts from the beginning rather than never checking anything again.
        run.LastCheckedDocumentId = candidates.Count < MaxDocumentsPerRun ? 0 : candidates[^1].Id;

        run.Findings = findings.ToStringOrNull();
        run.CompletedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return run;
    }

    private static void Record(
        ReconciliationRun run, FindingLog findings, int documentId, string title, string externalItemId, ItemExistenceResult result)
    {
        switch (result.Existence)
        {
            case ItemExistence.Exists:
                break;

            case ItemExistence.Missing:
                run.MissingCount++;
                findings.Append(string.Create(CultureInfo.InvariantCulture, $"#{documentId} «{title}» (Omeka {externalItemId}): λείπει από τον στόχο."));
                break;

            default:
                run.UnknownCount++;
                findings.Append(string.Create(CultureInfo.InvariantCulture, $"#{documentId} «{title}» (Omeka {externalItemId}): άγνωστη κατάσταση — {result.ErrorMessage}"));
                break;
        }
    }

    /// <summary>A capped line buffer — a whole window drifting at once must not overflow <see cref="ReconciliationRun.Findings"/>.</summary>
    private sealed class FindingLog
    {
        private readonly StringBuilder builder = new();
        private int lines;

        public void Append(string line)
        {
            if (lines > MaxFindingLines)
                return;

            // The cap is spent — say so once, then go quiet.
            if (lines == MaxFindingLines)
            {
                builder.AppendLine("… και άλλα.");
                lines++;
                return;
            }

            builder.AppendLine(line);
            lines++;
        }

        public string? ToStringOrNull() => builder.Length == 0 ? null : builder.ToString();
    }
}
