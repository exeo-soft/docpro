using DocPro.Data.Publishing;
using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>
/// Reads and writes cataloguing records.
/// </summary>
public interface IDocumentService
{
    Task<Document?> GetAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lookup by bare id across projects: the caller must verify access to
    /// <see cref="ProjectFile.ProjectId"/> before serving bytes. Null for a missing file or one
    /// whose record is soft-deleted.
    /// </summary>
    Task<ProjectFile?> FindFileAcrossProjectsAsync(int fileId, CancellationToken cancellationToken = default);

    /// <summary>Most recently touched record by this user, any status — used to default a new record's lookups.</summary>
    Task<Document?> GetMostRecentByUserAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a record built with <see cref="Document.CreateDraft"/>.
    /// </summary>
    Task AddAsync(Document document, string? createdBy, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves editable fields to PostgreSQL (last-write-wins, no row-version or DB locks).
    /// </summary>
    Task SaveAsync(Document document, string? modifiedBy, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and publishes the record locally, then immediately pushes metadata and any
    /// un-ingested scans directly to the configured publishing target (Omeka S).
    /// </summary>
    /// <exception cref="DocumentValidationException">A required field is empty.</exception>
    Task<DocumentPublishOutcome> PublishAsync(Document document, FormSchema schema, CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft-deletes the record and releases its scans. With <paramref name="alsoFromTarget"/>,
    /// immediately unpublishes the item from the configured publishing target if it was previously synced.
    /// </summary>
    Task DeleteAsync(int id, bool alsoFromTarget = false, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Document>> FindPossibleDuplicatesAsync(string title, int categoryId, int? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Of the given storage paths, the ones already attached to some active record in the current
    /// project, mapped to that record's id.
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> FindDocumentIdsByFilePathsAsync(IReadOnlyCollection<string> relativePaths, CancellationToken cancellationToken = default);

    /// <summary>Attaches a scan and returns the record's scans in page order.</summary>
    /// <exception cref="ScanAlreadyAttachedException">Another active record already claimed the same scan path.</exception>
    Task<IReadOnlyList<DocumentFile>> AddFileAsync(int documentId, DocumentFile file, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentFile>> RemoveFileAsync(int documentId, int fileId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentFile>> ReorderFilesAsync(int documentId, IReadOnlyList<int> orderedFileIds, CancellationToken cancellationToken = default);

    /// <summary>1-based <paramref name="pageIndex"/>.</summary>
    Task<(IReadOnlyList<DocumentSummary> Items, int TotalCount)> SearchAsync(DocumentSearchCriteria criteria, int pageIndex, int pageSize, CancellationToken cancellationToken = default);
}
