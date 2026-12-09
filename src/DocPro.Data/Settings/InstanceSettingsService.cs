using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Settings;

public sealed class InstanceSettingsService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IDataProtectionProvider dataProtectionProvider)
    : IInstanceSettingsService
{
    /// <summary>Shared with <c>ProjectSettingsService</c>: the AddProjects migration moved existing secrets across as ciphertext.</summary>
    internal const string ProtectionPurpose = "DocPro.InstanceSetting.v1";

    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);

    public async Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var setting = await db.InstanceSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        return setting is null ? null : setting.IsSecret ? _protector.Unprotect(setting.Value) : setting.Value;
    }

    public async Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var storedValue = isSecret ? _protector.Protect(value) : value;

        var setting = await db.InstanceSettings
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        if (setting is null)
        {
            db.InstanceSettings.Add(new InstanceSetting { Section = section, Key = key, Value = storedValue, IsSecret = isSecret });
        }
        else
        {
            setting.Value = storedValue;
            setting.IsSecret = isSecret;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
