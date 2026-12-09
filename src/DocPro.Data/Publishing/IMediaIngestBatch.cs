using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// One document's not-yet-ingested files, ready to hand to <see cref="IPublishingTarget.IngestMediaAsync"/>.
/// <para>
/// Disposable because the snapshots hold delegates that read from live storage — an FTPS connection,
/// say — so the storage has to outlive the ingest call, not the call that built the batch.
/// </para>
/// </summary>
public interface IMediaIngestBatch : IAsyncDisposable
{
    IReadOnlyList<DocumentMediaSnapshot> Media { get; }

    /// <summary>
    /// Files that cannot be sent at all, already shaped as failures — a file written under a storage
    /// provider that is no longer the active one has no stream to open. Reported rather than dropped:
    /// silently ingesting 299 of 300 pages is the failure mode worth avoiding here.
    /// </summary>
    IReadOnlyList<MediaIngestItemResult> Unresolvable { get; }
}
