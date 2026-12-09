namespace DocPro.Data.Publishing;

/// <summary>
/// Operational publishing actions executed directly against the configured publishing target
/// (Omeka S): listing failed records, retrying failed pushes, and backfilling records that were
/// published locally before a target was configured.
/// </summary>
public interface ISyncAdministrationService
{
    Task<IReadOnlyList<FailedSyncSummary>> GetFailedAsync(CancellationToken cancellationToken = default);

    /// <summary>Immediately pushes one document again. Returns true if the push succeeded.</summary>
    Task<bool> RetryAsync(int documentId, CancellationToken cancellationToken = default);

    /// <summary>Immediately retries every failed document. Returns how many succeeded.</summary>
    Task<int> RetryAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Immediately pushes published records that are not yet synced (or have un-ingested scans).
    /// Returns how many succeeded; zero when no target is configured.
    /// </summary>
    Task<int> BackfillAsync(CancellationToken cancellationToken = default);

    Task<MediaIngestSummary> GetMediaIngestSummaryAsync(CancellationToken cancellationToken = default);
}
