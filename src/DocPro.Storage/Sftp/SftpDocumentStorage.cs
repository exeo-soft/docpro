using DocPro.Core;
using DocPro.Storage.Internal;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace DocPro.Storage.Sftp;

/// <summary>
/// SFTP-backed storage (SSH file transfer — a different protocol from FTPS despite the name). The
/// <see cref="ISftpClient"/> is injected so tests can substitute it; <see cref="Create"/> builds the
/// real client together with the host-key check, and <see cref="SftpConnectionPool.Open"/> one on
/// a session kept between requests.
/// </summary>
public sealed class SftpDocumentStorage : IDocumentStorage
{
    private readonly SftpConnection _connection;
    private readonly string _root;
    private readonly SftpConnectionLease? _lease;
    private int _operationsRunning;
    private bool _broken;
    private bool _disposed;

    public SftpDocumentStorage(ISftpClient client, string remoteRootPath)
        : this(new SftpConnection(client), remoteRootPath, lease: null)
    {
    }

    internal SftpDocumentStorage(SftpConnection connection, string remoteRootPath, SftpConnectionLease? lease)
    {
        this._connection = connection;
        _root = remoteRootPath.TrimEnd('/');
        this._lease = lease;
    }

    public StorageCapabilities Capabilities { get; } = new(CanBrowse: true, CanSignUrl: false, CanSideload: false);

    /// <summary>
    /// The server's SHA256 host-key fingerprint as FileZilla/<c>ssh</c> print it (<c>SHA256:…</c>),
    /// once connected. Null for substituted clients and before the first operation.
    /// </summary>
    public string? ServerFingerprint => _connection.ServerFingerprint;

    /// <summary>
    /// A storage on its own session, closed on dispose — for the settings page's connection test,
    /// which exists to try the login and see the host key, both of which a pooled session skips.
    /// </summary>
    public static SftpDocumentStorage Create(SftpConnectionSettings settings, string remoteRootPath) =>
        new(SftpConnection.Create(settings), remoteRootPath, lease: null);

    public Task<StorageEntryMetadata> SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            var (bytes, metadata) = await ContentBuffer.ReadAllAsync(content, cancellationToken);
            var remotePath = ResolvePath(relativePath);
            await EnsureParentDirectoryAsync(client, remotePath, cancellationToken);

            using var upload = new MemoryStream(bytes);
            await client.UploadFileAsync(upload, remotePath, cancellationToken);
            return metadata;
        }, cancellationToken);

    public Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default) =>
        RunAsync<Stream>(async client =>
        {
            var buffer = new MemoryStream();
            await client.DownloadFileAsync(ResolvePath(relativePath), buffer, cancellationToken);
            buffer.Position = 0;
            return buffer;
        }, cancellationToken);

    /// <summary>SFTP reads are ranged requests, so closing the handle after a few bytes is clean.</summary>
    public Task<byte[]> ReadHeaderAsync(string relativePath, int byteCount, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            await using var stream = await client.OpenAsync(ResolvePath(relativePath), FileMode.Open, FileAccess.Read, cancellationToken);
            var header = new byte[byteCount];
            var read = await stream.ReadAtLeastAsync(header, byteCount, throwOnEndOfStream: false, cancellationToken);
            return header[..read];
        }, cancellationToken);

    public Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            await client.DeleteFileAsync(ResolvePath(relativePath), cancellationToken);
            return true;
        }, cancellationToken);

    public Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default) =>
        RunAsync(client => client.ExistsAsync(ResolvePath(relativePath), cancellationToken), cancellationToken);

    public Task<IReadOnlyList<StorageBrowseEntry>> BrowseAsync(string relativeFolderPath, CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<StorageBrowseEntry>>(async client =>
        {
            var entries = new List<StorageBrowseEntry>();
            await foreach (var item in client.ListDirectoryAsync(ResolvePath(relativeFolderPath), cancellationToken))
            {
                // SFTP listings carry "." and ".." like a shell does; symlinks and devices are skipped
                // the same way the FTPS provider skips anything that is not a file or a folder.
                if (item.Name is "." or ".." || !(item.IsDirectory || item.IsRegularFile))
                {
                    continue;
                }

                entries.Add(new StorageBrowseEntry(
                    item.Name,
                    CombineRelative(relativeFolderPath, item.Name),
                    item.IsDirectory,
                    item.IsRegularFile ? item.Length : null));
            }

            entries.Sort((a, b) => NaturalStringComparer.Instance.Compare(a.Name, b.Name));
            return entries;
        }, cancellationToken);

    public Task<Uri> GetSignedReadUrlAsync(string relativePath, TimeSpan validFor, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("SFTP storage cannot issue signed URLs.");

    /// <summary>
    /// Back to the pool only when the session is logged in, nothing failed on it, and nothing is
    /// still running on it — the picker can close mid-listing, and that listing would otherwise
    /// share the session with whoever took it next.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_lease is not null && !_broken && Volatile.Read(ref _operationsRunning) == 0 && _connection.IsConnected)
        {
            await _lease.Pool.ReturnAsync(_lease.Settings, _connection);
            return;
        }

        await _connection.DisposeAsync();
    }

    /// <summary>
    /// Connects if needed, then runs <paramref name="operation"/>. Anything thrown other than the
    /// server cleanly saying no — a cancelled transfer above all, which is every page the viewer
    /// moves past — marks the session as not fit to hand on.
    /// </summary>
    private async Task<T> RunAsync<T>(Func<ISftpClient, Task<T>> operation, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _operationsRunning);
        try
        {
            await _connection.EnsureConnectedAsync(cancellationToken);
            return await operation(_connection.Client);
        }
        catch (Exception ex) when (ex is not (SftpPathNotFoundException or SftpPermissionDeniedException))
        {
            _broken = true;
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _operationsRunning);
        }
    }

    private static async Task EnsureParentDirectoryAsync(ISftpClient client, string remotePath, CancellationToken cancellationToken)
    {
        var lastSlash = remotePath.LastIndexOf('/');
        if (lastSlash <= 0)
        {
            return;
        }

        var current = remotePath.StartsWith('/') ? "/" : string.Empty;
        foreach (var segment in remotePath[..lastSlash].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current is "" or "/" ? current + segment : $"{current}/{segment}";
            if (!await client.ExistsAsync(current, cancellationToken))
            {
                await client.CreateDirectoryAsync(current, cancellationToken);
            }
        }
    }

    private string ResolvePath(string relativePath) => $"{_root}/{relativePath.TrimStart('/')}";

    private static string CombineRelative(string folder, string name) =>
        string.IsNullOrEmpty(folder) ? name : $"{folder.TrimEnd('/')}/{name}";
}
