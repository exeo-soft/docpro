using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Publishes, updates, or unpublishes a record directly against the configured publishing target
/// (Omeka S) with no intermediate outbox queue or background polling worker.
/// </summary>
public interface IDocumentPublisher
{
    Task<DocumentPublishOutcome> PublishAsync(int documentId, CancellationToken cancellationToken = default);

    Task<UnpublishResult?> UnpublishAsync(string externalItemId, CancellationToken cancellationToken = default);
}
