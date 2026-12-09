using DocPro.Storage.Ftps;
using FluentFTP;
using FluentFTP.Exceptions;
using NSubstitute;

namespace DocPro.Storage.Tests;

public sealed class FtpsDocumentStorageTests
{
    private const string Root = "remote/root";

    private static (IAsyncFtpClient Client, FtpsDocumentStorage Storage) CreateSubject()
    {
        var client = Substitute.For<IAsyncFtpClient>();
        client.IsConnected.Returns(returnThis: false);
        return (client, new FtpsDocumentStorage(client, Root));
    }

    [Fact]
    public async Task SaveAsync_uploads_to_the_resolved_remote_path()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        string? uploadedPath = null;
        byte[]? uploadedBytes = null;

        client.UploadStream(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<FtpRemoteExists>(), Arg.Any<bool>(),
                Arg.Any<IProgress<FtpProgress>>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                uploadedPath = callInfo.ArgAt<string>(1);
                using var buffer = new MemoryStream();
                callInfo.ArgAt<Stream>(0).CopyTo(buffer);
                uploadedBytes = buffer.ToArray();
                return Task.FromResult(FtpStatus.Success);
            });

        var metadata = await storage.SaveAsync("doc/page1.jpg", new MemoryStream([1, 2, 3]), ct);

        Assert.Equal("remote/root/doc/page1.jpg", uploadedPath);
        Assert.Equal(new byte[] { 1, 2, 3 }, uploadedBytes);
        Assert.Equal(3, metadata.SizeBytes);
        await client.Received(1).Connect(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_deletes_the_resolved_remote_path()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();

        await storage.DeleteAsync("doc/page1.jpg", ct);

        await client.Received(1).DeleteFile("remote/root/doc/page1.jpg", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExistsAsync_returns_the_client_result()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.FileExists("remote/root/doc/page1.jpg", Arg.Any<CancellationToken>()).Returns(returnThis: true);

        Assert.True(await storage.ExistsAsync("doc/page1.jpg", ct));
    }

    [Fact]
    public async Task OpenReadAsync_returns_the_downloaded_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        var content = "hello"u8.ToArray();

        client.DownloadStream(Arg.Any<Stream>(), "remote/root/doc/page1.jpg", Arg.Any<long>(),
                Arg.Any<IProgress<FtpProgress>>(), Arg.Any<CancellationToken>(), Arg.Any<long>())
            .Returns(callInfo =>
            {
                callInfo.ArgAt<Stream>(0).Write(content);
                return Task.FromResult(true);
            });

        await using var stream = await storage.OpenReadAsync("doc/page1.jpg", ct);
        using var reader = new MemoryStream();
        await stream.CopyToAsync(reader, ct);

        Assert.Equal(content, reader.ToArray());
    }

    [Fact]
    public async Task BrowseAsync_maps_and_naturally_sorts_the_listing()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.GetListing("remote/root/doc", Arg.Any<CancellationToken>()).Returns(
        [
            new FtpListItem("p10.jpg", 1, FtpObjectType.File, DateTime.UtcNow),
            new FtpListItem("p1.jpg", 1, FtpObjectType.File, DateTime.UtcNow),
            new FtpListItem("sub", 0, FtpObjectType.Directory, DateTime.UtcNow),
        ]);

        var entries = await storage.BrowseAsync("doc", ct);

        Assert.Equal(["p1.jpg", "p10.jpg", "sub"], entries.Select(e => e.Name), StringComparer.Ordinal);
        Assert.True(entries.Single(e => string.Equals(e.Name, "sub", StringComparison.Ordinal)).IsFolder);
        Assert.Equal("doc/p1.jpg", entries.Single(e => string.Equals(e.Name, "p1.jpg", StringComparison.Ordinal)).RelativePath);
    }

    [Fact]
    public async Task GetSignedReadUrlAsync_is_not_supported()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, storage) = CreateSubject();

        await Assert.ThrowsAsync<NotSupportedException>(
            () => storage.GetSignedReadUrlAsync("doc/page1.jpg", TimeSpan.FromMinutes(5), ct));
    }

    [Fact]
    public void Capabilities_reflects_ftps_provider()
    {
        var (_, storage) = CreateSubject();

        Assert.Equal(new StorageCapabilities(CanBrowse: true, CanSignUrl: false, CanSideload: false), storage.Capabilities);
    }

    [Fact]
    public async Task ReadHeaderAsync_reads_the_first_bytes_of_a_download()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.OpenRead("remote/root/doc/page1.png", Arg.Any<FtpDataType>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new MemoryStream([.. Enumerable.Range(0, 100).Select(i => (byte)i)]));

        var header = await storage.ReadHeaderAsync("doc/page1.png", 8, ct);

        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, header);
    }

    /// <summary>
    /// Closing a download early is answered "426 transfer aborted", which FluentFTP throws as it
    /// reads the reply. Some servers send a second reply after it that nothing would read, and the
    /// next command would get it instead of its own — so the connection is dropped and the next
    /// operation logs in afresh.
    /// </summary>
    [Fact]
    public async Task ReadHeaderAsync_shrugs_off_the_aborted_transfer_and_reconnects_next_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.OpenRead(Arg.Any<string>(), Arg.Any<FtpDataType>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new AbortedOnCloseStream([0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37, 0x0A, 0x0A]));

        var header = await storage.ReadHeaderAsync("doc/scan.pdf", 8, ct);

        Assert.Equal("%PDF-1.7"u8.ToArray(), header);
        await client.Received(1).Disconnect(Arg.Any<CancellationToken>());
    }

    private sealed class AbortedOnCloseStream(byte[] content) : MemoryStream(content)
    {
        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            throw new FtpCommandException("426", "Failure writing network stream.");
        }
    }
}
