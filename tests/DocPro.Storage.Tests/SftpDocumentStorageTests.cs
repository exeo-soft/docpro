using DocPro.Storage.Sftp;
using NSubstitute;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace DocPro.Storage.Tests;

public sealed class SftpDocumentStorageTests
{
    private const string Root = "/remote/root";

    private static (ISftpClient Client, SftpDocumentStorage Storage) CreateSubject()
    {
        var client = Substitute.For<ISftpClient>();
        client.IsConnected.Returns(returnThis: false);
        return (client, new SftpDocumentStorage(client, Root));
    }

    private static ISftpFile Entry(string name, bool isDirectory, long length = 0)
    {
        var file = Substitute.For<ISftpFile>();
        file.Name.Returns(name);
        file.IsDirectory.Returns(isDirectory);
        file.IsRegularFile.Returns(!isDirectory);
        file.Length.Returns(length);
        return file;
    }

    private static async IAsyncEnumerable<ISftpFile> Listing(params ISftpFile[] files)
    {
        foreach (var file in files)
        {
            yield return file;
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task BrowseAsync_skips_dot_entries_and_naturally_sorts_the_listing()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        // Built before Returns(): configuring other substitutes inside it confuses NSubstitute.
        var listing = Listing(
            Entry(".", isDirectory: true),
            Entry("..", isDirectory: true),
            Entry("page10.jpg", isDirectory: false, length: 10),
            Entry("page2.jpg", isDirectory: false, length: 2),
            Entry("sub", isDirectory: true));
        client.ListDirectoryAsync("/remote/root/batch", Arg.Any<CancellationToken>()).Returns(listing);

        var entries = await storage.BrowseAsync("batch", ct);

        Assert.Equal(["page2.jpg", "page10.jpg", "sub"], entries.Select(e => e.Name), StringComparer.Ordinal);
        Assert.Equal("batch/page2.jpg", entries[0].RelativePath);
        Assert.Equal(2, entries[0].SizeBytes);
        Assert.True(entries[2].IsFolder);
        Assert.Null(entries[2].SizeBytes);
        await client.Received(1).ConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenReadAsync_returns_the_downloaded_bytes_from_the_resolved_path()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.DownloadFileAsync("/remote/root/doc/page1.jpg", Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                callInfo.ArgAt<Stream>(1).Write([7, 8, 9]);
                return Task.CompletedTask;
            });

        await using var stream = await storage.OpenReadAsync("doc/page1.jpg", ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);

        Assert.Equal(new byte[] { 7, 8, 9 }, buffer.ToArray());
    }

    [Fact]
    public async Task SaveAsync_creates_missing_parent_folders_before_uploading()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        client.ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(callInfo => !string.Equals(callInfo.ArgAt<string>(0), "/remote/root/doc", StringComparison.Ordinal));

        var metadata = await storage.SaveAsync("doc/page1.jpg", new MemoryStream([1, 2, 3]), ct);

        await client.Received(1).CreateDirectoryAsync("/remote/root/doc", Arg.Any<CancellationToken>());
        await client.DidNotReceive().CreateDirectoryAsync("/remote", Arg.Any<CancellationToken>());
        await client.Received(1).UploadFileAsync(Arg.Any<Stream>(), "/remote/root/doc/page1.jpg", Arg.Any<CancellationToken>());
        Assert.Equal(3, metadata.SizeBytes);
    }

    [Fact]
    public async Task GetSignedReadUrlAsync_is_not_supported()
    {
        var (_, storage) = CreateSubject();

        await Assert.ThrowsAsync<NotSupportedException>(() => storage.GetSignedReadUrlAsync("a.jpg", TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The picker releases its storage when the dialog closes, which can be while a slow server is
    /// still being connected to. Disposed underneath that attempt, the authentication methods it is
    /// about to use are gone, and SSH.NET fails with "Value cannot be null (waitHandle)".
    /// </summary>
    [Fact]
    public async Task Disposing_during_a_connection_attempt_waits_for_it_before_releasing_the_client()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, storage) = CreateSubject();
        var connecting = new TaskCompletionSource();
        client.ConnectAsync(Arg.Any<CancellationToken>()).Returns(connecting.Task);

        var browse = storage.BrowseAsync("", ct);
        var dispose = storage.DisposeAsync().AsTask();

        Assert.False(dispose.IsCompleted);
        client.DidNotReceive().Dispose();

        connecting.SetException(new SshOperationTimeoutException("Session operation has timed out"));
        await dispose;

        client.Received(1).Dispose();
        await Assert.ThrowsAsync<SshOperationTimeoutException>(() => browse);
    }
}
