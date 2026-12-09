using DocPro.Data.Cataloguing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

public sealed class SyncAdministrationService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IPublishingTargetResolver publishingTargetResolver,
    IDocumentPublisher documentPublisher) : ISyncAdministrationService
{
    private const int MaxFailedRows = 200;

    public async Task<IReadOnlyList<FailedSyncSummary>> GetFailedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        return await db.Documents
            .AsNoTracking()
            .Where(d => d.Sync.State == SyncState.Failed
                || d.Files.Any(f => f.IngestState == IngestState.Failed))
            .OrderByDescending(d => d.ModifiedAt)
            .Select(d => new FailedSyncSummary(
                d.Id,
                d.Title,
                d.Sync.State,
                d.Sync.LastError,
                d.ModifiedAt))
            .Take(MaxFailedRows)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> RetryAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var outcome = await documentPublisher.PublishAsync(documentId, cancellationToken);
        return outcome.TargetConfigured && outcome.Success;
    }

    public async Task<int> RetryAllAsync(CancellationToken cancellationToken = default)
    {
        if (await publishingTargetResolver.GetActiveAsync(cancellationToken) is null)
        {
            return 0;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var failedIds = await db.Documents
            .AsNoTracking()
            .Where(d => d.Sync.State == SyncState.Failed
                || d.Files.Any(f => f.IngestState == IngestState.Failed))
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        var succeeded = 0;
        foreach (var documentId in failedIds)
        {
            var outcome = await documentPublisher.PublishAsync(documentId, cancellationToken);
            if (outcome.Success)
            {
                succeeded++;
            }
        }

        return succeeded;
    }

    public async Task<int> BackfillAsync(CancellationToken cancellationToken = default)
    {
        if (await publishingTargetResolver.GetActiveAsync(cancellationToken) is null)
        {
            return 0;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var candidateIds = await db.Documents
            .AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Published
                && (d.Sync.State == SyncState.NotSynced
                    || d.Sync.State == SyncState.Pending
                    || (d.Sync.State == SyncState.Synced && d.Files.Any(f => f.IngestState != IngestState.Ingested))))
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        var succeeded = 0;
        foreach (var documentId in candidateIds)
        {
            var outcome = await documentPublisher.PublishAsync(documentId, cancellationToken);
            if (outcome.Success)
            {
                succeeded++;
            }
        }

        return succeeded;
    }

    public async Task<MediaIngestSummary> GetMediaIngestSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var counts = await db.DocumentFiles
            .AsNoTracking()
            .Join(
                db.Documents.Where(d => d.Sync.ExternalItemId != null),
                f => f.DocumentId,
                d => d.Id,
                (f, _) => f.IngestState)
            .GroupBy(state => state)
            .Select(group => new { State = group.Key, Count = group.Count() })
            .ToDictionaryAsync(x => x.State, x => x.Count, cancellationToken);

        return new MediaIngestSummary(
            counts.GetValueOrDefault(IngestState.Ingested),
            counts.GetValueOrDefault(IngestState.NotIngested),
            counts.GetValueOrDefault(IngestState.Failed));
    }
}
