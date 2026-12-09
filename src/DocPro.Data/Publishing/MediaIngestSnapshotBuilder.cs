using DocPro.Core;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Storage;
using DocPro.Publishing;
using DocPro.Storage;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

/// <summary>
/// Turns a document's pending <see cref="DocumentFile"/> rows into engine-side snapshots and, in
/// the same breath, decides how each one travels (PLAN.md §7.2). That decision belongs here rather
/// than in the target: it needs <see cref="StorageCapabilities"/> and the current project's settings,
/// neither of which the publishing engine can see.
/// </summary>
public sealed class MediaIngestSnapshotBuilder(
    IDbContextFactory<DocProDbContext> dbFactory,
    IDocumentStorageResolver storageResolver,
    IProjectSettingsService settings) : IMediaIngestSnapshotBuilder
{
    /// <summary>
    /// Long enough for Omeka to finish one download, short enough to be worthless if it leaks. The
    /// URL is minted per file at ingest time (PLAN.md §7.2), so this never has to cover a queue.
    /// </summary>
    private static readonly TimeSpan SignedUrlLifetime = TimeSpan.FromMinutes(15);

    public async Task<IMediaIngestBatch> BuildAsync(int documentId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var files = await db.DocumentFiles
            .AsNoTracking()
            .Where(f => f.DocumentId == documentId && f.IngestState != IngestState.Ingested)
            .OrderBy(f => f.SortOrder)
            .ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

        if (files.Count == 0)
            return MediaIngestBatch.Empty();

        var activeProvider = await settings.GetAsync("Storage", "Provider", cancellationToken);
        var storage = await storageResolver.GetActiveAsync(cancellationToken);
        var mode = await ResolveModeAsync(storage.Capabilities, cancellationToken);
        var sideloadPrefix = mode == MediaIngestMode.Sideload
            ? await settings.GetAsync("Omeka", "SideloadPathPrefix", cancellationToken)
            : null;

        var media = new List<DocumentMediaSnapshot>(files.Count);
        var unresolvable = new List<MediaIngestItemResult>();

        foreach (var file in files)
        {
            // The resolver hands back the *active* provider's storage, and a file remembers the
            // provider it was written under. After a provider switch those disagree, and reading the
            // old file through the new store would at best 404 and at worst hit an unrelated path.
            if (!string.Equals(file.StorageProvider, activeProvider, StringComparison.Ordinal))
            {
                unresolvable.Add(new MediaIngestItemResult(
                    MediaIngestCorrelation.ForFile(file.Id),
Success: false,
ExternalMediaId: null,
                    $"Το αρχείο είναι αποθηκευμένο στον provider '{file.StorageProvider}', ενώ ο ενεργός είναι '{activeProvider}'."));
                continue;
            }

            media.Add(BuildSnapshot(file, mode, sideloadPrefix, storage));
        }

        return new MediaIngestBatch(storage, media, unresolvable);
    }

    private static DocumentMediaSnapshot BuildSnapshot(
        DocumentFile file, MediaIngestMode mode, string? sideloadPrefix, IDocumentStorage storage) =>
        new(MediaIngestCorrelation.ForFile(file.Id), file.FileName, file.MimeType, mode)
        {
            SizeBytes = file.SizeBytes,
            SideloadFileName = mode == MediaIngestMode.Sideload ? CombineSideloadPath(sideloadPrefix, file.RelativePath) : null,
            GetSignedUrlAsync = mode == MediaIngestMode.SignedUrl
                ? async ct => (await storage.GetSignedReadUrlAsync(file.RelativePath, SignedUrlLifetime, ct)).AbsoluteUri
                : null,
            OpenReadAsync = mode == MediaIngestMode.Multipart
                ? ct => OpenVerifiedAsync(storage, file, ct)
                : null,
        };

    /// <summary>
    /// The scan, checked on its way to the public site: multipart reads every byte anyway, so its
    /// signature costs nothing here. That also catches what the attach-time check could not — scans
    /// attached before it existed, or swapped on the share since. Sideload and signed URLs never pass
    /// the bytes through the app, so for them the attach-time check is the only one.
    /// </summary>
    /// <exception cref="InvalidDataException">The file's first bytes are not what its type says.
    /// The multipart ingester reports that against this one file and carries on with the rest.</exception>
    internal static async Task<Stream> OpenVerifiedAsync(IDocumentStorage storage, DocumentFile file, CancellationToken cancellationToken)
    {
        var stream = await storage.OpenReadAsync(file.RelativePath, cancellationToken);
        if (await ScanFileFormats.StreamMatchesAsync(stream, file.MimeType, cancellationToken))
        {
            return stream;
        }

        await stream.DisposeAsync();
        throw new InvalidDataException(
            $"Το αρχείο '{file.FileName}' δεν δημοσιεύτηκε: τα περιεχόμενά του δεν αντιστοιχούν σε {file.MimeType}.");
    }

    /// <summary>
    /// Signed URL first, then sideload, then the multipart fallback that always works. The first two
    /// are mutually exclusive in practice (PLAN.md §7.1: cloud providers sign, filesystem ones mount).
    /// </summary>
    private async Task<MediaIngestMode> ResolveModeAsync(StorageCapabilities capabilities, CancellationToken cancellationToken)
    {
        if (capabilities.CanSignUrl)
            return MediaIngestMode.SignedUrl;

        // CanSideload is a fact about the provider — "a filesystem exists that Omeka could mount" —
        // not about this deployment. Whether it *is* mounted is something only the operator knows,
        // so sideload stays off until someone says otherwise (PLAN.md §7.1 footnote).
        if (capabilities.CanSideload)
        {
            var sideloadEnabled = await settings.GetAsync("Omeka", "SideloadEnabled", cancellationToken);
            if (string.Equals(sideloadEnabled, "true", StringComparison.OrdinalIgnoreCase))
                return MediaIngestMode.Sideload;
        }

        return MediaIngestMode.Multipart;
    }

    /// <summary>Our storage root and Omeka's <c>sideload_dir</c> are two different mount points onto the same files; the prefix is what bridges them.</summary>
    private static string CombineSideloadPath(string? prefix, string relativePath) =>
        string.IsNullOrWhiteSpace(prefix) ? relativePath : $"{prefix.Trim('/')}/{relativePath.TrimStart('/')}";
}
