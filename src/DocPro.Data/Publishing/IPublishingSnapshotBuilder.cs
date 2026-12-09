using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>Assembles a <see cref="DocumentPublishingSnapshot"/> from a real <c>Document</c> — shared by <see cref="IDryRunService"/> and the outbox worker so the two never diverge.</summary>
public interface IPublishingSnapshotBuilder
{
    Task<DocumentPublishingSnapshot> BuildAsync(int documentId, CancellationToken cancellationToken = default);
}
