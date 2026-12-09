using System.Globalization;
using System.Linq.Expressions;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Cataloguing;

public sealed class CategoryService(IDbContextFactory<DocProDbContext> dbFactory) : ICategoryService
{
    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public async Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Categories.Include(c => c.SubCategories).OrderBy(c => c.Name).ToListAsync(cancellationToken);
    }

    public async Task<Category> CreateAsync(string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var category = new Category { Name = name, NameEn = Blank(nameEn), ExternalItemSetId = externalItemSetId };
        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return category;
    }

    public async Task RenameAsync(int categoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {categoryId}."));

        category.Name = name;
        category.NameEn = Blank(nameEn);
        category.ExternalItemSetId = externalItemSetId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(int categoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {categoryId}."));

        await DocumentReferences.EnsureNoneAsync(
            db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).Where(d =>
                d.CategoryId == categoryId ||
                db.SubCategories.Any(s => s.Id == d.SubCategoryId && s.CategoryId == categoryId)),
            "Η κατηγορία",
            cancellationToken);

        db.Categories.Remove(category);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<SubCategory> AddSubCategoryAsync(int categoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var categoryExists = await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken);
        if (!categoryExists)
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {categoryId}."));

        var subCategory = new SubCategory { CategoryId = categoryId, Name = name, NameEn = Blank(nameEn), ExternalItemSetId = externalItemSetId };
        db.SubCategories.Add(subCategory);
        await db.SaveChangesAsync(cancellationToken);
        return subCategory;
    }

    public async Task RenameSubCategoryAsync(int subCategoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var subCategory = await db.SubCategories.SingleOrDefaultAsync(s => s.Id == subCategoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε υποκατηγορία με Id {subCategoryId}."));

        subCategory.Name = name;
        subCategory.NameEn = Blank(nameEn);
        subCategory.ExternalItemSetId = externalItemSetId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteSubCategoryAsync(int subCategoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var subCategory = await db.SubCategories.SingleOrDefaultAsync(s => s.Id == subCategoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε υποκατηγορία με Id {subCategoryId}."));

        await DocumentReferences.EnsureNoneAsync(
            db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).Where(d => d.SubCategoryId == subCategoryId),
            "Η υποκατηγορία",
            cancellationToken);

        db.SubCategories.Remove(subCategory);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetRetiredAsync(int categoryId, bool isRetired, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {categoryId}."));

        if (category.ExternalItemSetId is not null)
            throw new InvalidOperationException($"Η κατηγορία «{category.Name}» είναι συνδεδεμένη με item set· η κατάστασή της αλλάζει μόνο από την εισαγωγή σχήματος.");

        category.IsRetired = isRetired;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetSubCategoryRetiredAsync(int subCategoryId, bool isRetired, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var subCategory = await db.SubCategories.FirstOrDefaultAsync(s => s.Id == subCategoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε υποκατηγορία με Id {subCategoryId}."));

        if (subCategory.ExternalItemSetId is not null)
            throw new InvalidOperationException($"Η υποκατηγορία «{subCategory.Name}» είναι συνδεδεμένη με item set· η κατάστασή της αλλάζει μόνο από την εισαγωγή σχήματος.");

        subCategory.IsRetired = isRetired;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> MoveUnderAsync(int categoryId, int parentCategoryId, CancellationToken cancellationToken = default)
    {
        if (categoryId == parentCategoryId)
            throw new InvalidOperationException("Μια κατηγορία δεν μπορεί να μπει κάτω από τον εαυτό της.");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var category = await db.Categories.Include(c => c.SubCategories).FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {categoryId}."));

        if (!await db.Categories.AnyAsync(c => c.Id == parentCategoryId, cancellationToken))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε κατηγορία με Id {parentCategoryId}."));

        if (category.SubCategories.Count > 0)
            throw new InvalidOperationException("Η κατηγορία έχει δικές της υποκατηγορίες· μετακινήστε πρώτα εκείνες.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var subCategory = new SubCategory
        {
            CategoryId = parentCategoryId,
            Name = category.Name,
            NameEn = category.NameEn,
            ExternalItemSetId = category.ExternalItemSetId,
            IsRetired = category.IsRetired,
        };
        db.SubCategories.Add(subCategory);
        await db.SaveChangesAsync(cancellationToken);

        var moved = await ReclassifyAsync(
            db,
            d => d.CategoryId == categoryId,
            d => new DocumentClassification(parentCategoryId, subCategory.Id, d.DocumentTypeId),
            cancellationToken);

        db.Categories.Remove(category);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return moved;
    }

    public async Task<int> PromoteAsync(int subCategoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var subCategory = await db.SubCategories.FirstOrDefaultAsync(s => s.Id == subCategoryId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε υποκατηγορία με Id {subCategoryId}."));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var category = new Category
        {
            Name = subCategory.Name,
            NameEn = subCategory.NameEn,
            ExternalItemSetId = subCategory.ExternalItemSetId,
            IsRetired = subCategory.IsRetired,
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);

        var moved = await ReclassifyAsync(
            db,
            d => d.SubCategoryId == subCategoryId,
            d => new DocumentClassification(category.Id, SubCategoryId: null, d.DocumentTypeId),
            cancellationToken);

        db.SubCategories.Remove(subCategory);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return moved;
    }

    private static async Task<int> ReclassifyAsync(
        DocProDbContext db,
        Expression<Func<Document, bool>> filter,
        Func<Document, DocumentClassification> classify,
        CancellationToken cancellationToken)
    {
        var documents = await db.Documents
            .IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName])
            .Where(filter)
            .ToListAsync(cancellationToken);

        foreach (var document in documents)
        {
            document.Reclassify(classify(document));
            if (!document.IsDeleted && document.Sync.State is SyncState.Synced or SyncState.Failed)
            {
                document.MarkSyncPending();
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return documents.Count;
    }
}
