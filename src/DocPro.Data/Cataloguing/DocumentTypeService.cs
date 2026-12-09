using System.Globalization;

using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Cataloguing;

public sealed class DocumentTypeService(IDbContextFactory<DocProDbContext> dbFactory) : IDocumentTypeService
{
    public async Task<IReadOnlyList<DocumentType>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.DocumentTypes.OrderBy(t => t.Name).ToListAsync(cancellationToken);
    }

    public async Task<DocumentType> CreateAsync(string name, string? nameEn, string? externalTemplateId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var documentType = new DocumentType { Name = name, NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(), ExternalTemplateId = externalTemplateId };
        db.DocumentTypes.Add(documentType);
        await db.SaveChangesAsync(cancellationToken);
        return documentType;
    }

    public async Task RenameAsync(int documentTypeId, string name, string? nameEn, string? externalTemplateId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var documentType = await db.DocumentTypes.FirstOrDefaultAsync(t => t.Id == documentTypeId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε τύπος εγγράφου με Id {documentTypeId}."));

        documentType.Name = name;
        documentType.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        documentType.ExternalTemplateId = externalTemplateId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(int documentTypeId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var documentType = await db.DocumentTypes.FirstOrDefaultAsync(t => t.Id == documentTypeId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε τύπος εγγράφου με Id {documentTypeId}."));

        await DocumentReferences.EnsureNoneAsync(
            db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).Where(d => d.DocumentTypeId == documentTypeId),
            "Το είδος τεκμηρίου",
            cancellationToken);

        // Its form lineage (PLAN.md §6.5) is the history of what its records' fields meant; the FK
        // is Restrict, so it would refuse anyway.
        if (await db.FormTemplates.AnyAsync(t => t.DocumentTypeId == documentTypeId, cancellationToken))
            throw new InvalidOperationException("Το είδος τεκμηρίου έχει δικές του φόρμες πεδίων και δεν μπορεί να διαγραφεί.");

        db.DocumentTypes.Remove(documentType);
        await db.SaveChangesAsync(cancellationToken);
    }
}
