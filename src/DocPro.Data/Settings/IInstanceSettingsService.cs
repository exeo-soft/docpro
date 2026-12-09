namespace DocPro.Data.Settings;

/// <summary>Reads and writes <see cref="InstanceSetting"/> rows, transparently protecting secrets.</summary>
public interface IInstanceSettingsService
{
    /// <summary>Returns the value, unprotected if it was stored as a secret, or null if not set.</summary>
    Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default);

    /// <summary>Creates or updates a setting, protecting <paramref name="value"/> at rest when <paramref name="isSecret"/> is true.</summary>
    Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default);
}
