using System.Security.Cryptography;
using DocPro.Storage;
using DocPro.Storage.FileSystem;

namespace DocPro.Storage.Tests;

public sealed class FileSystemDocumentStorageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("docpro-storage-tests-").FullName;
    private readonly FileSystemDocumentStorage storage;

    public FileSystemDocumentStorageTests()
    {
        storage = new FileSystemDocumentStorage(root);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task SaveAsync_then_OpenReadAsync_round_trips_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = "hello world"u8.ToArray();
        await storage.SaveAsync("doc/page1.jpg", new MemoryStream(content), ct);

        await using var stream = await storage.OpenReadAsync("doc/page1.jpg", ct);
        using var reader = new MemoryStream();
        await stream.CopyToAsync(reader, ct);

        Assert.Equal(content, reader.ToArray());
    }

    [Fact]
    public async Task SaveAsync_returns_correct_size_and_checksum()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = "hello world"u8.ToArray();

        var metadata = await storage.SaveAsync("doc/page1.jpg", new MemoryStream(content), ct);

        Assert.Equal(content.Length, metadata.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), metadata.Sha256Checksum);
    }

    [Fact]
    public async Task ExistsAsync_reflects_saved_and_missing_files()
    {
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("doc/page1.jpg", new MemoryStream([1, 2, 3]), ct);

        Assert.True(await storage.ExistsAsync("doc/page1.jpg", ct));
        Assert.False(await storage.ExistsAsync("doc/missing.jpg", ct));
    }

    [Fact]
    public async Task DeleteAsync_removes_the_file()
    {
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("doc/page1.jpg", new MemoryStream([1, 2, 3]), ct);

        await storage.DeleteAsync("doc/page1.jpg", ct);

        Assert.False(await storage.ExistsAsync("doc/page1.jpg", ct));
    }

    [Fact]
    public async Task BrowseAsync_orders_entries_naturally()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var name in new[] { "p1.jpg", "p10.jpg", "p2.jpg" })
        {
            await storage.SaveAsync($"doc/{name}", new MemoryStream([1]), ct);
        }

        Directory.CreateDirectory(Path.Combine(root, "doc", "sub"));

        var entries = await storage.BrowseAsync("doc", ct);

        Assert.Equal(["p1.jpg", "p2.jpg", "p10.jpg", "sub"], entries.Select(e => e.Name), StringComparer.Ordinal);
    }

    [Fact]
    public async Task SaveAsync_rejects_path_traversal()
    {
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => storage.SaveAsync("../escape.jpg", new MemoryStream([1]), ct));
    }

    /// <summary>
    /// A folder next to the root whose name starts with the root's name — <c>scans-private</c>
    /// beside <c>scans</c> — is still outside it, even though its path starts with the root's text.
    /// </summary>
    [Fact]
    public async Task A_sibling_folder_sharing_the_roots_name_is_outside_the_root()
    {
        var ct = TestContext.Current.CancellationToken;
        var sibling = root + "-private";
        Directory.CreateDirectory(sibling);
        await File.WriteAllBytesAsync(Path.Combine(sibling, "secret.pdf"), [1], ct);

        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => storage.OpenReadAsync($"../{Path.GetFileName(sibling)}/secret.pdf", ct));
        }
        finally
        {
            Directory.Delete(sibling, recursive: true);
        }
    }

    [Fact]
    public async Task The_root_itself_can_be_browsed()
    {
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("page1.jpg", new MemoryStream([1]), ct);

        var entries = await storage.BrowseAsync("", ct);

        Assert.Equal(["page1.jpg"], entries.Select(e => e.Name), StringComparer.Ordinal);
    }

    [Fact]
    public async Task GetSignedReadUrlAsync_is_not_supported()
    {
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<NotSupportedException>(
            () => storage.GetSignedReadUrlAsync("doc/page1.jpg", TimeSpan.FromMinutes(5), ct));
    }

    [Fact]
    public void Capabilities_reflects_filesystem_provider()
    {
        Assert.Equal(new StorageCapabilities(CanBrowse: true, CanSignUrl: false, CanSideload: true), storage.Capabilities);
    }

    [Fact]
    public async Task ReadHeaderAsync_returns_only_the_first_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("doc/page1.png", new MemoryStream([.. Enumerable.Range(0, 100).Select(i => (byte)i)]), ct);

        var header = await storage.ReadHeaderAsync("doc/page1.png", 8, ct);

        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, header);
    }

    [Fact]
    public async Task ReadHeaderAsync_of_a_shorter_file_returns_all_of_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("doc/tiny.jpg", new MemoryStream([0xFF, 0xD8]), ct);

        Assert.Equal(new byte[] { 0xFF, 0xD8 }, await storage.ReadHeaderAsync("doc/tiny.jpg", 8, ct));
    }

    [Fact]
    public async Task ReadHeaderAsync_rejects_path_traversal()
    {
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => storage.ReadHeaderAsync("../escape.pdf", 8, ct));
    }
}
