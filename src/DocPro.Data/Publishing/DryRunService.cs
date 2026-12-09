using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Composition glue, same shape as <see cref="PublishingTargetResolver"/>: hands a
/// <see cref="IPublishingSnapshotBuilder"/>-assembled snapshot to the active target — the engine
/// layer never sees <c>Document</c>/<c>FieldDefinition</c> types directly (PLAN.md §3.2).
/// </summary>
public sealed class DryRunService(IPublishingSnapshotBuilder snapshotBuilder, IPublishingTargetResolver resolver) : IDryRunService
{
    public async Task<DryRunPreviewResult?> PreviewAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var target = await resolver.GetActiveAsync(cancellationToken);
        if (target is null)
            return null;

        var snapshot = await snapshotBuilder.BuildAsync(documentId, cancellationToken);
        return await target.BuildDryRunPreviewAsync(snapshot, cancellationToken);
    }

    public async Task<DryRunPushResult?> TestPushAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var target = await resolver.GetActiveAsync(cancellationToken);
        if (target is null)
            return null;

        var snapshot = await snapshotBuilder.BuildAsync(documentId, cancellationToken);
        return await target.TestPushAsync(snapshot, cancellationToken);
    }
}
