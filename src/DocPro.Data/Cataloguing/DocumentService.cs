using System.Globalization;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DocPro.Data.Cataloguing;

public sealed class DocumentService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IDocumentPublisher documentPublisher,
    TimeProvider timeProvider) : IDocumentService
{
    public async Task<Document?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Documents
            .Include(d => d.Files.OrderBy(f => f.SortOrder))
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
    }

    public async Task<ProjectFile?> FindFileAcrossProjectsAsync(int fileId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var documents = db.Documents.IgnoreQueryFilters([ProjectScoping.FilterName]);

        return await db.DocumentFiles
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(f => f.Id == fileId && documents.Any(d => d.Id == f.DocumentId))
            .Select(f => new ProjectFile(f, EF.Property<int>(f, ProjectScoping.PropertyName)))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<Document?> GetMostRecentByUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Documents
            .Where(d => d.CreatedBy == userId)
            .OrderByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(Document document, string? createdBy, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        document.RecordCreation(timeProvider.GetUtcNow(), createdBy);
        db.Documents.Add(document);

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Simple last-write-wins save with a single round-trip update. When an already-synced record
    /// is edited locally, it is marked <see cref="SyncState.Pending"/> until the user explicitly
    /// publishes/syncs it again (autosave never hits Omeka S).
    /// </summary>
    public async Task SaveAsync(Document document, string? modifiedBy, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var tracked = await GetTrackedAsync(db, document.Id, cancellationToken);
        tracked.CopyEditableStateFrom(document);
        tracked.RecordModification(timeProvider.GetUtcNow(), modifiedBy);

        if (tracked.Sync.State is SyncState.Synced or SyncState.Failed)
        {
            tracked.MarkSyncPending();
        }

        await db.SaveChangesAsync(cancellationToken);
        document.AcceptSaved(tracked);
    }

    /// <summary>
    /// Marks the document Published locally (validating required fields on first publish) and
    /// immediately pushes metadata + un-ingested scans to Omeka S via <see cref="IDocumentPublisher"/>.
    /// </summary>
    public async Task<DocumentPublishOutcome> PublishAsync(Document document, FormSchema schema, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var tracked = await GetTrackedAsync(db, document.Id, cancellationToken);
        if (tracked.Status != DocumentStatus.Published)
        {
            tracked.Publish(schema, timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        var outcome = await documentPublisher.PublishAsync(tracked.Id, cancellationToken);

        // Reload updated sync status & file ingest states so the caller's instance reflects the push.
        var refreshed = await db.Documents
            .AsNoTracking()
            .Include(d => d.Files.OrderBy(f => f.SortOrder))
            .SingleAsync(d => d.Id == tracked.Id, cancellationToken);

        document.AcceptSaved(refreshed);
        document.ReplaceScans(refreshed.Files);
        return outcome;
    }

    public async Task DeleteAsync(int id, bool alsoFromTarget = false, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε καταχώρηση με Id {id}."));

        var externalItemId = document.Sync.ExternalItemId;

        document.SoftDelete(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        await db.DocumentFiles
            .Where(f => f.DocumentId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.IsReleased, true), cancellationToken);

        if (alsoFromTarget && externalItemId is not null)
        {
            await documentPublisher.UnpublishAsync(externalItemId, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<Document>> FindPossibleDuplicatesAsync(string title, int categoryId, int? excludeId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var escapedTitle = EscapeLikePattern(title.Trim());

        var query = db.Documents.Where(d =>
            d.CategoryId == categoryId
            && EF.Functions.ILike(d.Title.Trim(), escapedTitle, "\\"));

        if (excludeId is int id)
        {
            query = query.Where(d => d.Id != id);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, int>> FindDocumentIdsByFilePathsAsync(IReadOnlyCollection<string> relativePaths, CancellationToken cancellationToken = default)
    {
        if (relativePaths.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var requestedByNormalized = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in relativePaths)
        {
            var key = path.TrimEnd().ToUpperInvariant();
            if (!requestedByNormalized.TryGetValue(key, out var list))
            {
                list = [];
                requestedByNormalized[key] = list;
            }

            list.Add(path);
        }

        var normalized = requestedByNormalized.Keys.ToList();

#pragma warning disable CA1304, CA1311, MA0011 // Npgsql translates string.ToUpper() to SQL upper(); ToUpperInvariant() is untranslatable.
        var matches = await db.DocumentFiles
            .AsNoTracking()
            .Where(f => !f.IsReleased && normalized.Contains(f.RelativePath.TrimEnd().ToUpper()))
            .Join(db.Documents, f => f.DocumentId, d => d.Id, (f, d) => new { f.RelativePath, DocumentId = d.Id })
            .ToListAsync(cancellationToken);
#pragma warning restore CA1304, CA1311, MA0011

        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in matches.GroupBy(m => m.RelativePath.TrimEnd().ToUpperInvariant(), StringComparer.Ordinal))
        {
            var minId = group.Min(m => m.DocumentId);
            if (requestedByNormalized.TryGetValue(group.Key, out var originalPaths))
            {
                foreach (var originalPath in originalPaths)
                {
                    result[originalPath] = minId;
                }
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<DocumentFile>> AddFileAsync(int documentId, DocumentFile file, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var document = await db.Documents
            .Include(d => d.Files)
            .SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε καταχώρηση με Id {documentId}."));

        file.DocumentId = documentId;
        if (file.SortOrder == 0)
        {
            file.SortOrder = document.Files.Count == 0 ? 1 : document.Files.Max(f => f.SortOrder) + 1;
        }

        db.DocumentFiles.Add(file);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ScanAlreadyAttachedException(file.RelativePath);
        }

        return await ScansOfAsync(db, documentId, cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentFile>> RemoveFileAsync(int documentId, int fileId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var file = await db.DocumentFiles.SingleOrDefaultAsync(f => f.Id == fileId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε αρχείο με Id {fileId}."));

        db.DocumentFiles.Remove(file);
        await db.SaveChangesAsync(cancellationToken);

        return await ScansOfAsync(db, documentId, cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentFile>> ReorderFilesAsync(int documentId, IReadOnlyList<int> orderedFileIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var filesById = await db.DocumentFiles
            .Where(f => f.DocumentId == documentId)
            .ToDictionaryAsync(f => f.Id, cancellationToken);

        for (var i = 0; i < orderedFileIds.Count; i++)
        {
            if (!filesById.TryGetValue(orderedFileIds[i], out var file))
            {
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Το αρχείο {orderedFileIds[i]} δεν ανήκει στην καταχώρηση {documentId}."));
            }

            file.SortOrder = i + 1;
        }

        await db.SaveChangesAsync(cancellationToken);

        return [.. filesById.Values.OrderBy(f => f.SortOrder)];
    }

    private static async Task<IReadOnlyList<DocumentFile>> ScansOfAsync(DocProDbContext db, int documentId, CancellationToken cancellationToken) =>
        await db.DocumentFiles
            .AsNoTracking()
            .Where(f => f.DocumentId == documentId)
            .OrderBy(f => f.SortOrder)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<DocumentSummary> Items, int TotalCount)> SearchAsync(DocumentSearchCriteria criteria, int pageIndex, int pageSize, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var query = db.Documents.AsQueryable();

        if (!string.IsNullOrWhiteSpace(criteria.TitleContains))
        {
            var escapedTerm = EscapeLikePattern(criteria.TitleContains.Trim());
            query = query.Where(d => EF.Functions.ILike(d.Title, $"%{escapedTerm}%", "\\"));
        }

        if (criteria.CategoryId is int categoryId)
            query = query.Where(d => d.CategoryId == categoryId);

        if (criteria.DocumentTypeId is int documentTypeId)
            query = query.Where(d => d.DocumentTypeId == documentTypeId);

        if (criteria.Status is DocumentStatus status)
            query = query.Where(d => d.Status == status);

        if (criteria.SubCategoryId is int subCategoryId)
            query = query.Where(d => d.SubCategoryId == subCategoryId);

        if (criteria.DocumentationDate is DateOnly documentationDate)
            query = query.Where(d => d.DocumentationDate == documentationDate);

        if (criteria.ModifiedOn is DateOnly modifiedOn)
        {
            var dayStart = LocalMidnightUtc(modifiedOn);
            var dayEnd = LocalMidnightUtc(modifiedOn.AddDays(1));
            query = query.Where(d => d.ModifiedAt >= dayStart && d.ModifiedAt < dayEnd);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var english = LocalizedText.IsEnglish;

        var items = await (
            from d in query
            join c in db.Categories on d.CategoryId equals c.Id
            join t in db.DocumentTypes on d.DocumentTypeId equals t.Id
            join s in db.SubCategories on d.SubCategoryId equals s.Id into subCategoryJoin
            from s in subCategoryJoin.DefaultIfEmpty()
            orderby d.ModifiedAt descending
            select new DocumentSummary(
                d.Id,
                d.Title,
                english && !string.IsNullOrEmpty(c.NameEn) ? c.NameEn! : c.Name,
                s == null ? null : english && !string.IsNullOrEmpty(s.NameEn) ? s.NameEn! : s.Name,
                english && !string.IsNullOrEmpty(t.NameEn) ? t.NameEn! : t.Name,
                d.Status, d.Sync.State, d.DocumentationDate, d.ModifiedAt, d.Files.Count))
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>
    /// PostgreSQL <c>timestamptz</c> parameters require UTC (<c>Offset == TimeSpan.Zero</c>).
    /// </summary>
    private static DateTimeOffset LocalMidnightUtc(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, TimeZoneInfo.Local.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static async Task<Document> GetTrackedAsync(DocProDbContext db, int id, CancellationToken cancellationToken) =>
        await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε καταχώρηση με Id {id}."));
}
