using DocPro.Core;

namespace DocPro.Data.Storage;

/// <summary>
/// Reads each scan's first bytes off the active storage and compares them with its extension
/// (<see cref="ScanFileFormats"/>). Only the header is fetched — for FTPS/SFTP the alternative is
/// downloading every page in full just to look at eight bytes of it.
/// </summary>
public sealed class ScanSignatureVerifier(IDocumentStorageResolver storageResolver) : IScanSignatureVerifier
{
    public async Task<IReadOnlyList<string>> FindMismatchesAsync(IReadOnlyList<string> relativePaths, CancellationToken cancellationToken = default)
    {
        if (relativePaths.Count == 0)
        {
            return [];
        }

        // One connection for the batch: for FTPS every GetActiveAsync is a fresh login, and for SFTP
        // possibly so.
        await using var storage = await storageResolver.GetActiveAsync(cancellationToken);

        var mismatched = new List<string>();
        foreach (var path in relativePaths)
        {
            if (ScanFileFormats.MimeTypeFor(path) is not { } mimeType)
            {
                mismatched.Add(path);
                continue;
            }

            var header = await storage.ReadHeaderAsync(path, ScanFileFormats.HeaderLength, cancellationToken);
            if (!ScanFileFormats.HeaderMatches(mimeType, header))
            {
                mismatched.Add(path);
            }
        }

        return mismatched;
    }
}
