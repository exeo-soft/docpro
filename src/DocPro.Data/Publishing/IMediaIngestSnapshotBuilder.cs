namespace DocPro.Data.Publishing;

/// <summary>
/// Builds the media half of a publish (PLAN.md §7.2), the counterpart to
/// <see cref="IPublishingSnapshotBuilder"/> for metadata. The <c>Document</c>/<c>DocumentFile</c>
/// entities stay on this side of the engine boundary (PLAN.md §3.2); what crosses is a list of
/// correlation-keyed snapshots.
/// </summary>
public interface IMediaIngestSnapshotBuilder
{
    /// <summary>Returns an empty batch — never null — when the document has nothing left to ingest.</summary>
    Task<IMediaIngestBatch> BuildAsync(int documentId, CancellationToken cancellationToken = default);
}
