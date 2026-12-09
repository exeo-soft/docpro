using DocPro.Core;
using DocPro.Storage.Internal;
using FluentFTP;
using FluentFTP.Exceptions;

namespace DocPro.Storage.Ftps;

/// <summary>
/// FTPS-backed storage (PLAN.md §7). The <see cref="IAsyncFtpClient"/> is injected so tests can
/// substitute it — building a properly configured client (host/port/credentials/TLS) is the
/// resolver's job, not this class's.
/// </summary>
public sealed class FtpsDocumentStorage(IAsyncFtpClient client, string remoteRootPath) : IDocumentStorage
{
    private readonly string root = remoteRootPath.TrimEnd('/');

    public StorageCapabilities Capabilities { get; } = new(CanBrowse: true, CanSignUrl: false, CanSideload: false);

    public async Task<StorageEntryMetadata> SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        var (bytes, metadata) = await ContentBuffer.ReadAllAsync(content, cancellationToken);
        using var upload = new MemoryStream(bytes);
        await client.UploadStream(upload, ResolvePath(relativePath), FtpRemoteExists.Overwrite, createRemoteDir: true, token: cancellationToken);
        return metadata;
    }

    public async Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        var buffer = new MemoryStream();
        await client.DownloadStream(buffer, ResolvePath(relativePath), token: cancellationToken);
        buffer.Position = 0;
        return buffer;
    }

    /// <summary>
    /// FTP has no ranged read: this starts the download and walks away after the header. The server
    /// answers that with "426 transfer aborted", which FluentFTP throws while closing the stream, and
    /// some servers follow it with a second reply nothing would read — the next command would then
    /// get it in place of its own. So a cut-short transfer also drops the connection, and the next
    /// operation logs in afresh: one login per checked file, safe on every server.
    /// </summary>
    public async Task<byte[]> ReadHeaderAsync(string relativePath, int byteCount, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        var stream = await client.OpenRead(ResolvePath(relativePath), FtpDataType.Binary, restart: 0, checkIfFileExists: true, cancellationToken);

        var header = new byte[byteCount];
        var read = 0;
        try
        {
            read = await stream.ReadAtLeastAsync(header, byteCount, throwOnEndOfStream: false, cancellationToken);
        }
        finally
        {
            try
            {
                await stream.DisposeAsync();
            }
            catch (FtpCommandException)
            {
                // The 426 for walking away mid-transfer — expected, and the reason for the disconnect below.
            }

            // Fewer bytes than asked for means the whole file came through and the transfer ended normally.
            if (read == byteCount)
            {
                await client.Disconnect(cancellationToken);
            }
        }

        return header[..read];
    }

    public async Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        await client.DeleteFile(ResolvePath(relativePath), cancellationToken);
    }

    public async Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        return await client.FileExists(ResolvePath(relativePath), cancellationToken);
    }

    public async Task<IReadOnlyList<StorageBrowseEntry>> BrowseAsync(string relativeFolderPath, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        var listing = await client.GetListing(ResolvePath(relativeFolderPath), cancellationToken);

        var entries = listing
            .Where(item => item.Type is FtpObjectType.Directory or FtpObjectType.File)
            // FluentFTP reports -1 when the server's listing format carries no size.
            .Select(item => new StorageBrowseEntry(
                item.Name,
                CombineRelative(relativeFolderPath, item.Name),
                item.Type == FtpObjectType.Directory,
                item.Type == FtpObjectType.File && item.Size >= 0 ? item.Size : null))
            .OrderBy(entry => entry.Name, NaturalStringComparer.Instance)
            .ToList();

        return entries;
    }

    public Task<Uri> GetSignedReadUrlAsync(string relativePath, TimeSpan validFor, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("FTPS storage cannot issue signed URLs.");

    public async ValueTask DisposeAsync()
    {
        if (client.IsConnected)
        {
            await client.Disconnect();
        }

        await client.DisposeAsync();
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (!client.IsConnected)
        {
            await client.Connect(cancellationToken);
        }
    }

    private string ResolvePath(string relativePath) => $"{root}/{relativePath.TrimStart('/')}";

    private static string CombineRelative(string folder, string name) =>
        string.IsNullOrEmpty(folder) ? name : $"{folder.TrimEnd('/')}/{name}";
}
