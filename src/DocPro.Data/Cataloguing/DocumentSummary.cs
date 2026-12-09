namespace DocPro.Data.Cataloguing;

/// <summary>
/// A row in the document list — a display-only projection joining lookup
/// names, since <see cref="Document"/> intentionally has no <c>Category</c>/<c>DocumentType</c>
/// navigation properties (one-directional FK only, matching this codebase's style).
/// </summary>
public sealed record DocumentSummary(
    int Id,
    string Title,
    string CategoryName,
    string? SubCategoryName,
    string DocumentTypeName,
    DocumentStatus Status,
    SyncState SyncState,
    DateOnly? DocumentationDate,
    DateTimeOffset ModifiedAt,
    int FileCount);
