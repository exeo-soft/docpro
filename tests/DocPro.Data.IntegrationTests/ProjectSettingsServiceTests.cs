using DocPro.Data.Projects;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §3.2: each project keeps its own connection settings, secrets protected the same way as before.</summary>
public sealed class ProjectSettingsServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly EphemeralDataProtectionProvider _protection = new();
    private TestDatabase _database = null!;
    private int _other;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ProjectSettingsServiceTests));
        _other = await _database.AddProjectAsync("other");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private ProjectSettingsService ServiceFor(int projectId) => new(_database.ForProject(projectId), _protection);

    [Fact]
    public async Task A_projects_settings_are_not_seen_by_another_project()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Omeka", "BaseUrl", "https://a.example", isSecret: false, Ct);

        Assert.Null(await ServiceFor(_other).GetAsync("Omeka", "BaseUrl", Ct));
        Assert.Equal("https://a.example", await ServiceFor(_database.ProjectId).GetAsync("Omeka", "BaseUrl", Ct));
    }

    [Fact]
    public async Task The_same_key_holds_a_different_value_in_each_project()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Storage", "Provider", "Ftps", isSecret: false, Ct);
        await ServiceFor(_other).SetAsync("Storage", "Provider", "LocalDisk", isSecret: false, Ct);

        Assert.Equal("Ftps", await ServiceFor(_database.ProjectId).GetAsync("Storage", "Provider", Ct));
        Assert.Equal("LocalDisk", await ServiceFor(_other).GetAsync("Storage", "Provider", Ct));
    }

    [Fact]
    public async Task Secrets_are_protected_at_rest_and_read_back_in_clear()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Omeka", "KeyCredential", "s3cret", isSecret: true, Ct);

        await using var db = _database.CreateDbContext();
        var stored = await db.ProjectSettings.SingleAsync(Ct);
        Assert.NotEqual("s3cret", stored.Value, StringComparer.Ordinal);
        Assert.Equal("s3cret", await ServiceFor(_database.ProjectId).GetAsync("Omeka", "KeyCredential", Ct));
    }

    [Fact]
    public async Task Setting_a_key_again_overwrites_it()
    {
        var service = ServiceFor(_database.ProjectId);
        await service.SetAsync("Storage", "RootPath", @"D:\scans", isSecret: false, Ct);
        await service.SetAsync("Storage", "RootPath", @"E:\scans", isSecret: false, Ct);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.ProjectSettings.CountAsync(Ct));
        Assert.Equal(@"E:\scans", await service.GetAsync("Storage", "RootPath", Ct));
    }
}
