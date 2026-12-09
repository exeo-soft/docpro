using DocPro.Data.Projects;
using DocPro.Data.Storage;
using DocPro.Storage.Sftp;
using NSubstitute;

namespace DocPro.Data.Tests;

public sealed class DocumentStorageResolverTests
{
    [Fact]
    public async Task A_project_without_storage_says_so_with_its_own_exception()
    {
        var settings = Substitute.For<IProjectSettingsService>();
        settings.GetAsync("Storage", "Provider", Arg.Any<CancellationToken>()).Returns((string?)null);

        await Assert.ThrowsAsync<StorageNotConfiguredException>(
            () => new DocumentStorageResolver(settings, new SftpConnectionPool(TimeProvider.System)).GetActiveAsync(TestContext.Current.CancellationToken));
    }
}
