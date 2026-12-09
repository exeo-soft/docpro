using DocPro.Data.Projects;
using DocPro.Publishing;
using DocPro.Publishing.OmekaS;

namespace DocPro.Data.Publishing;

/// <summary>
/// Composition glue: <see cref="DocPro.Publishing.OmekaS"/> cannot depend on
/// <see cref="DocPro.Data"/> (engine boundary, PLAN.md §3.2), but connection config lives in
/// the current project's settings, which does. Reads settings fresh on every call — this is
/// diagnostic/low-frequency code (connection tests, provisioning), not a hot path.
/// </summary>
public sealed class PublishingTargetResolver(IProjectSettingsService settings, OmekaApiClient apiClient) : IPublishingTargetResolver
{
    public async Task<IPublishingTarget?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await settings.GetAsync("Omeka", "Enabled", cancellationToken);
        if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
            return null;

        var baseUrl = await settings.GetAsync("Omeka", "BaseUrl", cancellationToken);
        var keyIdentity = await settings.GetAsync("Omeka", "KeyIdentity", cancellationToken);
        var keyCredential = await settings.GetAsync("Omeka", "KeyCredential", cancellationToken);

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(keyIdentity) || string.IsNullOrWhiteSpace(keyCredential))
            return null;

        // Absent means public: the setting arrived after the first installs, and items that only an
        // Omeka S admin can see was the surprise, not the intent.
        var publishAsPublic = await settings.GetAsync("Omeka", "PublishAsPublic", cancellationToken);
        var connection = new OmekaConnectionSettings(baseUrl, keyIdentity, keyCredential,
            PublishAsPublic: !string.Equals(publishAsPublic, "false", StringComparison.OrdinalIgnoreCase));
        return new OmekaSPublishingTarget(apiClient, connection);
    }
}
