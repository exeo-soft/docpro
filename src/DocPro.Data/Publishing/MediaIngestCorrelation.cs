using System.Globalization;

namespace DocPro.Data.Publishing;

/// <summary>
/// The <c>Type:Id</c> correlation-key idiom from Phase 4B provisioning, in one place this time —
/// the builder writes these keys and the outbox worker reads them back, and they have to agree.
/// </summary>
internal static class MediaIngestCorrelation
{
    private const string FilePrefix = "DocumentFile:";

    public static string ForFile(int documentFileId) =>
        FilePrefix + documentFileId.ToString(CultureInfo.InvariantCulture);

    public static bool TryParseFileId(string correlationKey, out int documentFileId)
    {
        documentFileId = 0;
        return correlationKey.StartsWith(FilePrefix, StringComparison.Ordinal)
            && int.TryParse(correlationKey.AsSpan(FilePrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out documentFileId);
    }
}
