using System.Globalization;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

public sealed class PublishingSchemaImportService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IPublishingTargetResolver targetResolver,
    IProjectSettingsService settings,
    TimeProvider timeProvider) : IPublishingSchemaImportService
{
    public async Task<SchemaImportCatalogResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        var (schema, error) = await ReadSchemaAsync(cancellationToken);
        if (schema is null)
            return SchemaImportCatalogResult.Failed(error!);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return SchemaImportCatalogResult.Succeeded(SchemaImportCatalogBuilder.Build(await LoadLocalStateAsync(db, cancellationToken), schema));
    }

    public Task<SchemaImportReport> PreviewAsync(SchemaImportSelection selection, CancellationToken cancellationToken = default) =>
        RunAsync(selection, apply: false, cancellationToken);

    public Task<SchemaImportReport> ApplyAsync(SchemaImportSelection selection, CancellationToken cancellationToken = default) =>
        RunAsync(selection, apply: true, cancellationToken);

    private async Task<(PublishingSchema? Schema, string? Error)> ReadSchemaAsync(CancellationToken cancellationToken)
    {
        var target = await targetResolver.GetActiveAsync(cancellationToken);
        if (target is null)
            return (null, "Η δημοσίευση δεν είναι ενεργοποιημένη ή δεν έχει ρυθμιστεί πλήρως.");

        var read = await target.ReadSchemaAsync(cancellationToken);
        return read.Success && read.Schema is not null
            ? (read.Schema, null)
            : (null, read.ErrorMessage ?? "Αποτυχία ανάγνωσης του σχήματος από τον στόχο δημοσίευσης.");
    }

    /// <summary>
    /// A preview is the same run with the save left out: the plan is made on tracked entities and
    /// the context is simply thrown away, so the two can never disagree about the rules.
    /// </summary>
    private async Task<SchemaImportReport> RunAsync(SchemaImportSelection selection, bool apply, CancellationToken cancellationToken)
    {
        var (schema, error) = await ReadSchemaAsync(cancellationToken);
        if (schema is null)
            return SchemaImportReport.Failed(error!);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var plan = SchemaImporter.Plan(await LoadLocalStateAsync(db, cancellationToken), schema, selection, now);

        // Import never moves a record onto another form, so these counts are the same before and
        // after — what the preview tells the admin is which records the gate will hold back.
        var localTemplateIds = db.FormTemplates.Where(t => t.SourceTemplateExternalId == null).Select(t => t.Id);
        var localSchemaDocuments = await db.Documents.CountAsync(d => localTemplateIds.Contains(d.TemplateVersionId), cancellationToken);
        var localSchemaDocumentsAlreadyPublished = await db.Documents.CountAsync(
            d => localTemplateIds.Contains(d.TemplateVersionId) && d.Sync.ExternalItemId != null,
            cancellationToken);

        var report = plan.ToReport(localSchemaDocuments, localSchemaDocumentsAlreadyPublished);
        if (!apply)
            return report;

        // Two saves, one transaction: a new form needs its document type's id, and a new select
        // field its vocabulary's, and neither exists until the first save.
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            db.Categories.AddRange(plan.NewCategories);
            db.Vocabularies.AddRange(plan.NewVocabularies);
            db.DocumentTypes.AddRange(plan.NewDocumentTypes);
            db.PublishingMappings.AddRange(plan.NewMappings);
            await db.SaveChangesAsync(cancellationToken);

            plan.BindGeneratedIds();
            db.FormTemplates.RemoveRange(plan.DraftsToDiscard);
            db.FormTemplates.AddRange(plan.NewTemplates.Select(pending => pending.Template));
            await db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        // PLAN.md §6.2: Active requires a successful import; this is what records one.
        await settings.SetAsync("Omeka", "SchemaImportedAt", now.ToString("O", CultureInfo.InvariantCulture), isSecret: false, cancellationToken);
        return report;
    }

    private static async Task<SchemaImportLocalState> LoadLocalStateAsync(DocProDbContext db, CancellationToken cancellationToken)
    {
        var categories = await db.Categories.Include(c => c.SubCategories).ToListAsync(cancellationToken);
        var vocabularies = await db.Vocabularies.Include(v => v.Terms).ToListAsync(cancellationToken);
        var documentTypes = await db.DocumentTypes.ToListAsync(cancellationToken);
        var mappings = await db.PublishingMappings.ToListAsync(cancellationToken);
        var fieldKeys = await db.FieldDefinitions.Select(f => f.Key).Distinct().ToListAsync(cancellationToken);

        var latestPublished = await db.FormTemplates
            .Include(t => t.Fields)
            .Where(t => t.DocumentTypeId != null && t.State == FormTemplateState.Published)
            .Where(t => !db.FormTemplates.Any(newer =>
                newer.DocumentTypeId == t.DocumentTypeId &&
                newer.State == FormTemplateState.Published &&
                newer.Version > t.Version))
            .ToListAsync(cancellationToken);

        var drafts = await db.FormTemplates
            .Include(t => t.Fields)
            .Where(t => t.DocumentTypeId != null && t.State == FormTemplateState.Draft)
            .ToListAsync(cancellationToken);

        return new SchemaImportLocalState
        {
            Categories = categories,
            Vocabularies = vocabularies,
            DocumentTypes = documentTypes,
            LatestPublishedByType = latestPublished.ToDictionary(t => t.DocumentTypeId!.Value),
            DraftsByType = drafts.ToDictionary(t => t.DocumentTypeId!.Value),
            Mappings = mappings,
            FieldKeysEverUsed = fieldKeys.ToHashSet(StringComparer.Ordinal),
        };
    }
}
