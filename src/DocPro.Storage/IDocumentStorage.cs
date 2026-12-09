namespace DocPro.Storage;

/// <summary>
/// Pluggable document storage (PLAN.md §7 / D17). <see cref="RelativePath"/> arguments are
/// always "/"-separated, regardless of the underlying provider or OS.
/// </summary>
public interface IDocumentStorage : IAsyncDisposable
{
    StorageCapabilities Capabilities { get; }

    Task<StorageEntryMetadata> SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// The file's first <paramref name="byteCount"/> bytes (all of it, if shorter) — enough to check
    /// its signature (DocPro.Core.ScanFileFormats) without fetching the rest. Unlike
    /// <see cref="OpenReadAsync"/>, which buffers the whole file for FTPS/SFTP.
    /// </summary>
    Task<byte[]> ReadHeaderAsync(string relativePath, int byteCount, CancellationToken cancellationToken = default);

    Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>Only valid when <see cref="StorageCapabilities.CanBrowse"/> is true; throws <see cref="NotSupportedException"/> otherwise.</summary>
    Task<IReadOnlyList<StorageBrowseEntry>> BrowseAsync(string relativeFolderPath, CancellationToken cancellationToken = default);

    /// <summary>Only valid when <see cref="StorageCapabilities.CanSignUrl"/> is true; throws <see cref="NotSupportedException"/> otherwise.</summary>
    Task<Uri> GetSignedReadUrlAsync(string relativePath, TimeSpan validFor, CancellationToken cancellationToken = default);
}
