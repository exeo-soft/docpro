using DocPro.Data.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectSettingsService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IDataProtectionProvider dataProtectionProvider)
    : IProjectSettingsService
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(InstanceSettingsService.ProtectionPurpose);

    public async Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var setting = await db.ProjectSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        return setting is null ? null : setting.IsSecret ? _protector.Unprotect(setting.Value) : setting.Value;
    }

    public async Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var storedValue = isSecret ? _protector.Protect(value) : value;

        var setting = await db.ProjectSettings
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        if (setting is null)
        {
            // ProjectId is stamped by DocProDbContext from the context's current project.
            db.ProjectSettings.Add(new ProjectSetting { Section = section, Key = key, Value = storedValue, IsSecret = isSecret });
        }
        else
        {
            setting.Value = storedValue;
            setting.IsSecret = isSecret;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
