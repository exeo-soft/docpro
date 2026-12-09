using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.DataProtection;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §6.5: the settings a project's existing records depend on cannot be pulled out from under them.</summary>
public sealed class ProjectSettingsGuardTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private ProjectSettingsService _settings = null!;
    private ProjectSettingsGuard _guard = null!;
    private Catalogue _catalogue = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ProjectSettingsGuardTests));
        _settings = new ProjectSettingsService(_database, new EphemeralDataProtectionProvider());
        _guard = new ProjectSettingsGuard(_database, _settings);
        _catalogue = await Catalogue.SeedAsync(_database);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_first_publishing_address_is_never_blocked()
    {
        await AddRecordAsync(published: true);

        Assert.False((await _guard.CheckPublishingAsync("https://omeka.example", Ct)).IsBlocked);
    }

    [Fact]
    public async Task The_publishing_address_can_change_while_nothing_is_published()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://old.example", isSecret: false, Ct);
        await AddRecordAsync(published: false);

        Assert.False((await _guard.CheckPublishingAsync("https://new.example", Ct)).IsBlocked);
    }

    [Fact]
    public async Task The_publishing_address_is_locked_once_a_record_is_published()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://old.example", isSecret: false, Ct);
        await AddRecordAsync(published: true);

        var result = await _guard.CheckPublishingAsync("https://new.example", Ct);

        Assert.Equal([SettingsGuardMessage.PublishingAddressLockedByPublishedRecords], result.Blocking);
    }

    [Fact]
    public async Task Re_saving_the_same_address_with_a_trailing_slash_is_not_a_change()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://omeka.example", isSecret: false, Ct);
        await AddRecordAsync(published: true);

        Assert.False((await _guard.CheckPublishingAsync(" https://OMEKA.example/ ", Ct)).IsBlocked);
    }

    [Fact]
    public async Task Sharing_an_address_with_another_project_warns()
    {
        var other = await _database.AddProjectAsync("other");
        await new ProjectSettingsService(_database.ForProject(other), new EphemeralDataProtectionProvider())
            .SetAsync("Omeka", "BaseUrl", "https://omeka.example/", isSecret: false, Ct);

        var result = await _guard.CheckPublishingAsync("https://omeka.example", Ct);

        Assert.False(result.IsBlocked);
        Assert.Equal([SettingsGuardMessage.PublishingAddressSharedWithAnotherProject], result.Warnings);
    }

    [Fact]
    public async Task Storage_can_move_while_no_files_are_linked()
    {
        await StoreFtpsAsync("/scans");

        Assert.False((await _guard.CheckStorageAsync(new StorageLocation("LocalDisk", @"D:\scans", null, null, null), Ct)).IsBlocked);
    }

    [Theory]
    [InlineData("LocalDisk", "/scans")]
    [InlineData("Ftps", "/elsewhere")]
    [InlineData("Ftps", "/Scans")]
    public async Task Storage_provider_or_root_is_locked_once_files_are_linked(string provider, string root)
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var result = await _guard.CheckStorageAsync(new StorageLocation(provider, root, "ftp.example", 21, "scanner"), Ct);

        Assert.Equal([SettingsGuardMessage.StorageLocationLockedByLinkedFiles], result.Blocking);
    }

    /// <summary>Review focus 4: re-saving the same folder with cosmetic differences must not lock the admin out.</summary>
    [Theory]
    [InlineData("/scans/")]
    [InlineData(" /scans ")]
    [InlineData("\\scans")]
    public async Task Trailing_slash_and_whitespace_are_not_a_relocation(string root)
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var result = await _guard.CheckStorageAsync(new StorageLocation("Ftps", root, "ftp.example", 21, "scanner"), Ct);

        Assert.False(result.IsBlocked);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Changing_the_host_or_password_with_files_linked_only_warns()
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var hostChange = await _guard.CheckStorageAsync(new StorageLocation("Ftps", "/scans", "ftp2.example", 21, "scanner"), Ct);
        var passwordChange = await _guard.CheckStorageAsync(new StorageLocation("Ftps", "/scans", "ftp.example", 21, "scanner", CredentialChanged: true), Ct);

        Assert.Equal((false, SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles), (hostChange.IsBlocked, hostChange.Warnings.Single()));
        Assert.Equal((false, SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles), (passwordChange.IsBlocked, passwordChange.Warnings.Single()));
    }

    private async Task StoreFtpsAsync(string root)
    {
        await _settings.SetAsync("Storage", "Provider", "Ftps", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsRemoteRootPath", root, isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsHost", "ftp.example", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsPort", "21", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsUsername", "scanner", isSecret: false, Ct);
    }

    private async Task<Document> AddRecordAsync(bool published)
    {
        var document = Document.CreateDraft("Πρακτικό", _catalogue.Classification, _catalogue.ImportedTemplateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        if (published)
        {
            document.RecordSyncOutcome("77", SyncState.Synced, "hash", DateTimeOffset.UtcNow);
        }

        await using var db = _database.CreateDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private async Task AddFileAsync()
    {
        var document = await AddRecordAsync(published: false);
        await using var db = _database.CreateDbContext();
        db.DocumentFiles.Add(new DocumentFile
        {
            DocumentId = document.Id,
            SortOrder = 1,
            StorageProvider = "Ftps",
            RelativePath = "2026/1.jpg",
            FileName = "1.jpg",
            MimeType = "image/jpeg",
        });
        await db.SaveChangesAsync(Ct);
    }
}
