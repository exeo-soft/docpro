using DocPro.Core;
using DocPro.Storage.Internal;

namespace DocPro.Storage.FileSystem;

/// <summary>
/// Filesystem-backed storage rooted at <paramref name="rootPath"/>. Covers both the LocalDisk
/// and Smb (NAS) options from PLAN.md §7 — a UNC path (\\nas\share\...) and a local path go
/// through the exact same <see cref="System.IO"/> calls, so there is no separate Smb type.
/// </summary>
public sealed class FileSystemDocumentStorage(string rootPath) : IDocumentStorage
{
    private readonly string root = Path.GetFullPath(rootPath);

    public StorageCapabilities Capabilities { get; } = new(CanBrowse: true, CanSignUrl: false, CanSideload: true);

    public async Task<StorageEntryMetadata> SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default)
    {
        var (bytes, metadata) = await ContentBuffer.ReadAllAsync(content, cancellationToken);
        var fullPath = ResolvePath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken);
        return metadata;
    }

    public Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream>(File.OpenRead(ResolvePath(relativePath)));

    public async Task<byte[]> ReadHeaderAsync(string relativePath, int byteCount, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(ResolvePath(relativePath));
        var header = new byte[byteCount];
        var read = await stream.ReadAtLeastAsync(header, byteCount, throwOnEndOfStream: false, cancellationToken);
        return header[..read];
    }

    public Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        File.Delete(ResolvePath(relativePath));
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(ResolvePath(relativePath)));

    public Task<IReadOnlyList<StorageBrowseEntry>> BrowseAsync(string relativeFolderPath, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolvePath(relativeFolderPath);
        var entries = new List<StorageBrowseEntry>();

        foreach (var directory in Directory.EnumerateDirectories(fullPath))
        {
            var name = Path.GetFileName(directory);
            entries.Add(new StorageBrowseEntry(name, CombineRelative(relativeFolderPath, name), IsFolder: true));
        }

        // FileInfo rather than the path overload: the enumeration already carries the length on
        // every platform this runs on, so the size costs nothing extra here.
        foreach (var file in new DirectoryInfo(fullPath).EnumerateFiles())
        {
            entries.Add(new StorageBrowseEntry(file.Name, CombineRelative(relativeFolderPath, file.Name), IsFolder: false, file.Length));
        }

        entries.Sort((a, b) => NaturalStringComparer.Instance.Compare(a.Name, b.Name));
        return Task.FromResult<IReadOnlyList<StorageBrowseEntry>>(entries);
    }

    public Task<Uri> GetSignedReadUrlAsync(string relativePath, TimeSpan validFor, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("LocalDisk/Smb storage cannot issue signed URLs.");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private string ResolvePath(string relativePath)
    {
        var combined = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        // Compared as a relative path rather than by prefix: "C:\scans-private" starts with "C:\scans".
        var fromRoot = Path.GetRelativePath(root, combined);
        var escapes = Path.IsPathRooted(fromRoot)
            || string.Equals(fromRoot, "..", StringComparison.Ordinal)
            || fromRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        return escapes
            ? throw new UnauthorizedAccessException($"Path '{relativePath}' escapes the storage root.")
            : combined;
    }

    private static string CombineRelative(string folder, string name) =>
        string.IsNullOrEmpty(folder) ? name : $"{folder.TrimEnd('/')}/{name}";
}
