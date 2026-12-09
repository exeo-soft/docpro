using System.Globalization;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DocPro.Data.Publishing;

/// <summary>
/// Direct Omeka S publisher: pushes metadata and any un-ingested scans immediately when a user
/// clicks Publish or an administrator triggers Retry / Backfill, persisting the outcome right on
/// the <see cref="Document"/> and its <see cref="DocumentFile"/> rows.
/// </summary>
public sealed partial class DocumentPublisher(
    IDbContextFactory<DocProDbContext> dbFactory,
    IPublishingTargetResolver targetResolver,
    IPublishingSnapshotBuilder snapshotBuilder,
    IMediaIngestSnapshotBuilder mediaBuilder,
    TimeProvider timeProvider,
    ILogger<DocumentPublisher> logger) : IDocumentPublisher
{
    private const string NotPublishableMessage =
        "Η καταχώρηση ακολουθεί τοπικό σχήμα που δεν εισήχθη από τον στόχο δημοσίευσης· δεν αποστέλλεται.";

    public async Task<DocumentPublishOutcome> PublishAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var target = await targetResolver.GetActiveAsync(cancellationToken);
        if (target is null)
        {
            return DocumentPublishOutcome.NotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var document = await db.Documents
            .Include(d => d.Files)
            .SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (document is null)
        {
            return DocumentPublishOutcome.Failed(externalItemId: null, string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε καταχώρηση με Id {documentId}."));
        }

        if (!await IsPublishableAsync(db, document, cancellationToken))
        {
            document.MarkNotPublishable(NotPublishableMessage);
            await db.SaveChangesAsync(cancellationToken);
            return DocumentPublishOutcome.NotPublishable(NotPublishableMessage);
        }

        var metadataOutcome = await PushMetadataAsync(db, target, document, cancellationToken);
        if (!metadataOutcome.Success || metadataOutcome.ExternalItemId is null)
        {
            return metadataOutcome;
        }

        var mediaError = await IngestPendingMediaAsync(db, target, document, metadataOutcome.ExternalItemId, cancellationToken);
        return DocumentPublishOutcome.Succeeded(metadataOutcome.ExternalItemId, mediaError);
    }

    private async Task<DocumentPublishOutcome> PushMetadataAsync(
        DocProDbContext db,
        IPublishingTarget target,
        Document document,
        CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await snapshotBuilder.BuildAsync(document.Id, cancellationToken);
            var payloadHash = PublishingPayloadHash.Compute(snapshot);

            if (document.Sync.ExternalItemId is not null
                && string.Equals(payloadHash, document.Sync.LastSyncedPayloadHash, StringComparison.Ordinal))
            {
                document.RecordSyncOutcome(document.Sync.ExternalItemId, SyncState.Synced, payloadHash, timeProvider.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                return DocumentPublishOutcome.Succeeded(document.Sync.ExternalItemId);
            }

            var pushResult = document.Sync.ExternalItemId is string existingId
                ? await target.UpdateAsync(existingId, snapshot, cancellationToken)
                : await target.PublishAsync(snapshot, cancellationToken);

            if (!pushResult.Success)
            {
                var error = pushResult.ErrorMessage ?? "Αποτυχία αποστολής στον στόχο δημοσίευσης.";
                document.MarkSyncFailed(error);
                await db.SaveChangesAsync(cancellationToken);
                Log.PublishFailed(logger, document.Id, error);
                return DocumentPublishOutcome.Failed(document.Sync.ExternalItemId, error);
            }

            var externalItemId = pushResult.ExternalItemId ?? document.Sync.ExternalItemId;
            document.RecordSyncOutcome(externalItemId, SyncState.Synced, payloadHash, timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return DocumentPublishOutcome.Succeeded(externalItemId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = $"Απρόβλεπτο σφάλμα: {ex.Message}";
            document.MarkSyncFailed(message);
            await db.SaveChangesAsync(cancellationToken);
            Log.PublishThrew(logger, document.Id, ex);
            return DocumentPublishOutcome.Failed(document.Sync.ExternalItemId, message);
        }
    }

    public async Task<UnpublishResult?> UnpublishAsync(string externalItemId, CancellationToken cancellationToken = default)
    {
        var target = await targetResolver.GetActiveAsync(cancellationToken);
        if (target is null)
        {
            return null;
        }

        try
        {
            return await target.UnpublishAsync(externalItemId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.UnpublishThrew(logger, externalItemId, ex);
            return new UnpublishResult(Success: false, ErrorMessage: ex.Message);
        }
    }

    private async Task<string?> IngestPendingMediaAsync(
        DocProDbContext db,
        IPublishingTarget target,
        Document document,
        string externalItemId,
        CancellationToken cancellationToken)
    {
        if (document.Files.All(f => f.IngestState == IngestState.Ingested))
        {
            return null;
        }

        try
        {
            await using var batch = await mediaBuilder.BuildAsync(document.Id, cancellationToken);
            if (batch.Media.Count == 0 && batch.Unresolvable.Count == 0)
            {
                return null;
            }

            var result = await target.IngestMediaAsync(externalItemId, batch.Media, cancellationToken);
            var results = new List<MediaIngestItemResult>(result.Results);
            results.AddRange(batch.Unresolvable);

            ApplyFileResults(document, results);
            await db.SaveChangesAsync(cancellationToken);

            var failures = results.Count(r => !r.Success);
            var pending = batch.Media.Count - result.Results.Count;
            if (result.FatalError is not null)
            {
                return string.Create(CultureInfo.InvariantCulture, $"Η μεταφορά αρχείων διακόπηκε με {pending} αρχεία σε εκκρεμότητα: {result.FatalError}");
            }

            if (failures > 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{failures} από {results.Count} αρχεία απέτυχαν: {results.First(r => !r.Success).ErrorMessage}");
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.MediaIngestThrew(logger, document.Id, ex);
            return $"Απρόβλεπτο σφάλμα μεταφοράς αρχείων: {ex.Message}";
        }
    }

    private static void ApplyFileResults(Document document, IReadOnlyList<MediaIngestItemResult> results)
    {
        var filesById = document.Files.ToDictionary(f => f.Id);
        foreach (var result in results)
        {
            if (MediaIngestCorrelation.TryParseFileId(result.CorrelationKey, out var fileId)
                && filesById.TryGetValue(fileId, out var file))
            {
                file.IngestState = result.Success ? IngestState.Ingested : IngestState.Failed;
                if (result.Success)
                {
                    file.ExternalMediaId = result.ExternalMediaId;
                }
            }
        }
    }

    private static Task<bool> IsPublishableAsync(DocProDbContext db, Document document, CancellationToken cancellationToken) =>
        db.FormTemplates.AnyAsync(t => t.Id == document.TemplateVersionId && t.SourceTemplateExternalId != null, cancellationToken);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Direct publish failed for document {DocumentId}: {ErrorMessage}")]
        public static partial void PublishFailed(ILogger logger, int documentId, string errorMessage);

        [LoggerMessage(Level = LogLevel.Error, Message = "Direct publish threw for document {DocumentId}.")]
        public static partial void PublishThrew(ILogger logger, int documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Direct media ingest threw for document {DocumentId}.")]
        public static partial void MediaIngestThrew(ILogger logger, int documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Direct unpublish threw for external item {ExternalItemId}.")]
        public static partial void UnpublishThrew(ILogger logger, string externalItemId, Exception exception);
    }
}
