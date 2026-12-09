using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>Builds the currently-configured <see cref="IPublishingTarget"/> from the current project's settings (PLAN.md §6.1/D7) — mirrors <c>IDocumentStorageResolver</c>.</summary>
public interface IPublishingTargetResolver
{
    /// <summary>Null when publishing is disabled or not fully configured yet (PLAN.md §6.2 — the Disabled state means no target, not an error).</summary>
    Task<IPublishingTarget?> GetActiveAsync(CancellationToken cancellationToken = default);
}
