using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using DocPro.Publishing;
using Microsoft.Extensions.Logging;

namespace DocPro.Data.Storage;

public sealed partial class DocumentFileContentReader(
    IProjectSettingsService settings,
    IDocumentStorageResolver storageResolver,
    IPublishingTargetResolver publishingTargetResolver,
    ILogger<DocumentFileContentReader> logger) : IDocumentFileContentReader
{
    public async Task<DocumentFileContent?> OpenAsync(DocumentFile file, CancellationToken cancellationToken = default)
    {
        var fromSource = await TryOpenFromSourceAsync(file, cancellationToken);
        if (fromSource is not null)
        {
            return fromSource;
        }

        if (file.ExternalMediaId is null)
        {
            return null;
        }

        var target = await publishingTargetResolver.GetActiveAsync(cancellationToken);
        if (target is null)
        {
            return null;
        }

        var download = await target.DownloadMediaAsync(file.ExternalMediaId, cancellationToken);
        if (download is null)
        {
            Log.TargetFallbackFailed(logger, file.Id, file.ExternalMediaId);
            return null;
        }

        return new DocumentFileContent(new MemoryStream(download.Content), download.ContentType, FromPublishingTarget: true);
    }

    private async Task<DocumentFileContent?> TryOpenFromSourceAsync(DocumentFile file, CancellationToken cancellationToken)
    {
#pragma warning disable CA1031 // Every provider fails differently (IO, socket, FTP, SSH, not configured);
        // all of them mean the same thing here — try the target.
        try
        {
            // A file attached under a provider that is no longer active is not at this path in the
            // new source; reading the same relative path there could serve some other scan.
            var activeProvider = await settings.GetAsync("Storage", "Provider", cancellationToken);
            if (!string.Equals(file.StorageProvider, activeProvider, StringComparison.Ordinal))
            {
                return null;
            }

            // Disposed here, not by the caller: every provider hands back a stream that outlives
            // it (a FileStream, or a buffer for FTPS/SFTP), and for FTPS/SFTP an undisposed store
            // is an open, logged-in connection per image request (or, for SFTP, one never returned to
            // the pool for the next request).
            await using var storage = await storageResolver.GetActiveAsync(cancellationToken);
            var stream = await storage.OpenReadAsync(file.RelativePath, cancellationToken);
            return new DocumentFileContent(stream, file.MimeType, FromPublishingTarget: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.SourceReadFailed(logger, ex, file.Id);
            return null;
        }
#pragma warning restore CA1031
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read file {FileId} from the storage source; trying the publishing target.")]
        public static partial void SourceReadFailed(ILogger logger, Exception exception, int fileId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "File {FileId} could not be read back from the publishing target either (media {ExternalMediaId}).")]
        public static partial void TargetFallbackFailed(ILogger logger, int fileId, string externalMediaId);
    }
}
