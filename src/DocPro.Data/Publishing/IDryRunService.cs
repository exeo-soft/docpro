using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>Builds and optionally test-pushes a document's Omeka payload (PLAN.md §6.4 step 6). Both methods return null when publishing isn't configured.</summary>
public interface IDryRunService
{
    Task<DryRunPreviewResult?> PreviewAsync(int documentId, CancellationToken cancellationToken = default);

    Task<DryRunPushResult?> TestPushAsync(int documentId, CancellationToken cancellationToken = default);
}
