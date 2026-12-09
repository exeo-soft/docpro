using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectSettingsGuard(
    IDbContextFactory<DocProDbContext> dbFactory,
    IProjectSettingsService settings) : IProjectSettingsGuard
{
    public async Task<SettingsGuardResult> CheckPublishingAsync(string proposedBaseUrl, CancellationToken cancellationToken = default)
    {
        var proposed = NormalizeUrl(proposedBaseUrl);
        var current = NormalizeUrl(await settings.GetAsync("Omeka", "BaseUrl", cancellationToken));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        List<SettingsGuardMessage> blocking = [];
        List<SettingsGuardMessage> warnings = [];

        // Soft-deleted records count: their ExternalItemId still names an item on the old instance.
        if (current.Length > 0
            && !string.Equals(current, proposed, StringComparison.OrdinalIgnoreCase)
            && await db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).AnyAsync(d => d.Sync.ExternalItemId != null, cancellationToken))
        {
            blocking.Add(SettingsGuardMessage.PublishingAddressLockedByPublishedRecords);
        }

        if (proposed.Length > 0)
        {
            // Cross-project on purpose (spec §4.2): BaseUrl is not a secret, and the warning is the point.
            var currentProjectId = db.CurrentProjectId;
            var otherAddresses = await db.ProjectSettings
                .IgnoreQueryFilters([ProjectScoping.FilterName])
                .Where(s => s.Section == "Omeka" && s.Key == "BaseUrl"
                    && EF.Property<int>(s, ProjectScoping.PropertyName) != currentProjectId)
                .Select(s => s.Value)
                .ToListAsync(cancellationToken);

            if (otherAddresses.Any(a => string.Equals(NormalizeUrl(a), proposed, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add(SettingsGuardMessage.PublishingAddressSharedWithAnotherProject);
            }
        }

        return new SettingsGuardResult(blocking, warnings);
    }

    public async Task<SettingsGuardResult> CheckStorageAsync(StorageLocation proposed, CancellationToken cancellationToken = default)
    {
        var current = await ReadStorageAsync(cancellationToken);
        if (current.Provider.Length == 0)
        {
            return SettingsGuardResult.Clear;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.DocumentFiles.AnyAsync(cancellationToken))
        {
            return SettingsGuardResult.Clear;
        }

        if (!string.Equals(current.Provider, proposed.Provider, StringComparison.Ordinal)
            || !SamePath(current.Provider, current.RootPath, proposed.RootPath))
        {
            return new SettingsGuardResult([SettingsGuardMessage.StorageLocationLockedByLinkedFiles], []);
        }

        var connectionChanged = !string.Equals(current.Host?.Trim(), proposed.Host?.Trim(), StringComparison.OrdinalIgnoreCase)
            || current.Port != proposed.Port
            || !string.Equals(current.Username?.Trim(), proposed.Username?.Trim(), StringComparison.Ordinal)
            || proposed.CredentialChanged;

        return connectionChanged
            ? new SettingsGuardResult([], [SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles])
            : SettingsGuardResult.Clear;
    }

    private async Task<StorageLocation> ReadStorageAsync(CancellationToken cancellationToken)
    {
        var provider = await settings.GetAsync("Storage", "Provider", cancellationToken) ?? string.Empty;
        var (rootKey, hostKey, portKey, userKey) = provider switch
        {
            "Ftps" => ("FtpsRemoteRootPath", "FtpsHost", "FtpsPort", "FtpsUsername"),
            "Sftp" => ("SftpRemoteRootPath", "SftpHost", "SftpPort", "SftpUsername"),
            _ => ("RootPath", (string?)null, (string?)null, (string?)null),
        };

        async Task<string?> Read(string? key) => key is null ? null : await settings.GetAsync("Storage", key, cancellationToken);

        var portRaw = await Read(portKey);
        return new StorageLocation(
            provider,
            await Read(rootKey),
            await Read(hostKey),
            int.TryParse(portRaw, CultureInfo.InvariantCulture, out var port) ? port : null,
            await Read(userKey));
    }

    private static string NormalizeUrl(string? url) => (url ?? string.Empty).Trim().TrimEnd('/');

    /// <summary>Windows shares compare without case; FTP/SFTP servers usually do not.</summary>
    private static bool SamePath(string provider, string? a, string? b) =>
        string.Equals(
            NormalizePath(a),
            NormalizePath(b),
            provider is "LocalDisk" or "Smb" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string NormalizePath(string? path) => (path ?? string.Empty).Trim().Replace('\\', '/').TrimEnd('/');
}
