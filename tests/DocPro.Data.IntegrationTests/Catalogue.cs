using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// The lookups every record needs before it can be inserted (the classification foreign keys are
/// real constraints), plus one form version imported from the target and one local one — the two
/// sides of the publishing gate (PLAN.md §6.5).
/// </summary>
public sealed record Catalogue(
    int CategoryId,
    int SubCategoryId,
    int OtherCategoryId,
    int DocumentTypeId,
    int ImportedTemplateId,
    int LocalTemplateId)
{
    public DocumentClassification Classification => new(CategoryId, SubCategoryId, DocumentTypeId);

    public static async Task<Catalogue> SeedAsync(TestDatabase database, int? projectId = null)
    {
        await using var db = database.CreateDbContext(projectId ?? database.ProjectId);

        var category = new Category { Name = "Δημοτικό Συμβούλιο" };
        var otherCategory = new Category { Name = "Πολεοδομία" };
        var documentType = new DocumentType { Name = "Πρακτικό" };
        db.AddRange(category, otherCategory, documentType);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var subCategory = new SubCategory { CategoryId = category.Id, Name = "Αποφάσεις" };
        var imported = new FormTemplate { Name = "Πρακτικό", Version = 1, State = FormTemplateState.Published, DocumentTypeId = documentType.Id, SourceTemplateExternalId = "12" };
        var local = new FormTemplate { Name = "Τοπικό", Version = 1, State = FormTemplateState.Published };
        db.AddRange(subCategory, imported, local);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        return new Catalogue(category.Id, subCategory.Id, otherCategory.Id, documentType.Id, imported.Id, local.Id);
    }
}
