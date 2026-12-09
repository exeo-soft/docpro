namespace DocPro.Data.Projects;

/// <summary>
/// Reads and writes the current project's <see cref="ProjectSetting"/> rows (Omeka, storage, basic
/// field layout), transparently protecting secrets. "Current" is the scope's <see cref="IProjectContext"/>.
/// </summary>
public interface IProjectSettingsService
{
    /// <summary>Returns the value, unprotected if it was stored as a secret, or null if not set.</summary>
    Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default);

    /// <summary>Creates or updates a setting, protecting <paramref name="value"/> at rest when <paramref name="isSecret"/> is true.</summary>
    Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default);
}
