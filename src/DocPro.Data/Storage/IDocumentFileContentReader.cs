using DocPro.Data.Cataloguing;

namespace DocPro.Data.Storage;

/// <summary>
/// Reads a scan for display: from the storage source first, and — when the source cannot serve it
/// and the file was already uploaded — from the publishing target instead. The source stays the
/// master copy; the target is only a fallback so a NAS or SFTP outage does not blank the viewer.
/// </summary>
public interface IDocumentFileContentReader
{
    /// <summary>Null when neither the source nor the target could provide the file.</summary>
    Task<DocumentFileContent?> OpenAsync(DocumentFile file, CancellationToken cancellationToken = default);
}
