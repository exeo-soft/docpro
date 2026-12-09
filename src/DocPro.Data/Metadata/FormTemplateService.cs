using System.Globalization;

using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Metadata;

public sealed class FormTemplateService(IDbContextFactory<DocProDbContext> dbFactory, TimeProvider timeProvider) : IFormTemplateService
{
    public async Task<FormTemplate?> GetLatestPublishedAsync(int? documentTypeId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await QueryLatestPublishedAsync(db, documentTypeId, cancellationToken);
    }

    public async Task<FormTemplate?> GetCurrentDraftAsync(int? documentTypeId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await QueryCurrentDraftAsync(db, documentTypeId, cancellationToken);
    }

    public async Task<FormTemplate?> GetByIdAsync(int templateId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.FormTemplates
            .Include(t => t.Fields.OrderBy(f => f.DisplayOrder))
            .SingleOrDefaultAsync(t => t.Id == templateId, cancellationToken);
    }

    public async Task<FormTemplate> CreateOrOpenDraftAsync(int? documentTypeId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var existingDraft = await QueryCurrentDraftAsync(db, documentTypeId, cancellationToken);
        if (existingDraft is not null)
        {
            return existingDraft;
        }

        var latestPublished = await QueryLatestPublishedAsync(db, documentTypeId, cancellationToken);
        var draft = new FormTemplate
        {
            Name = latestPublished?.Name ?? "Νέο πρότυπο",
            Version = (latestPublished?.Version ?? 0) + 1,
            State = FormTemplateState.Draft,
            DocumentTypeId = documentTypeId,
            // A local edit on top of an imported version is still that template's shape, plus
            // whatever was added here — the added fields simply have no mapping until someone maps them.
            SourceTemplateExternalId = latestPublished?.SourceTemplateExternalId,
        };

        if (latestPublished is not null)
        {
            foreach (var field in latestPublished.Fields)
            {
                draft.Fields.Add(new FieldDefinition
                {
                    Key = field.Key,
                    LabelEl = field.LabelEl,
                    LabelEn = field.LabelEn,
                    FieldType = field.FieldType,
                    IsRequired = field.IsRequired,
                    IsSearchable = field.IsSearchable,
                    IsDeprecated = field.IsDeprecated,
                    DisplayOrder = field.DisplayOrder,
                    ColumnSpan = field.ColumnSpan,
                    GroupName = field.GroupName,
                    GroupNameEn = field.GroupNameEn,
                    ValidationJson = field.ValidationJson,
                    DefaultValue = field.DefaultValue,
                    VocabularyId = field.VocabularyId,
                });
            }
        }

        db.FormTemplates.Add(draft);
        await db.SaveChangesAsync(cancellationToken);
        return draft;
    }

    public async Task<FieldDefinition> AddFieldAsync(int draftTemplateId, FieldDefinition field, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var template = await db.FormTemplates
            .Include(t => t.Fields)
            .SingleOrDefaultAsync(t => t.Id == draftTemplateId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε πρότυπο με Id {draftTemplateId}."));

        if (template.State != FormTemplateState.Draft)
        {
            throw new InvalidOperationException("Πεδία προστίθενται μόνο σε πρότυπο σε κατάσταση Πρόχειρο.");
        }

        if (!FieldKeyValidator.IsValid(field.Key))
        {
            throw new InvalidOperationException($"Το κλειδί '{field.Key}' δεν έχει έγκυρη μορφή.");
        }

        var keyEverUsed = await db.FieldDefinitions.AnyAsync(f => f.Key == field.Key, cancellationToken);
        if (keyEverUsed)
        {
            throw new InvalidOperationException($"Το κλειδί '{field.Key}' έχει ήδη χρησιμοποιηθεί και δεν επαναχρησιμοποιείται.");
        }

        if (field.DisplayOrder == 0)
        {
            field.DisplayOrder = template.Fields.Count == 0 ? 1 : template.Fields.Max(f => f.DisplayOrder) + 1;
        }

        field.TemplateId = template.Id;
        db.FieldDefinitions.Add(field);
        await db.SaveChangesAsync(cancellationToken);
        return field;
    }

    public async Task UpdateFieldAsync(int fieldId, Action<FieldDefinition> configure, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var field = await GetDraftFieldAsync(db, fieldId, cancellationToken);
        configure(field);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ChangeFieldTypeAsync(int fieldId, FieldType newType, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var field = await GetDraftFieldAsync(db, fieldId, cancellationToken);
        if (!FieldTypeCompatibility.CanChangeType(field.FieldType, newType))
        {
            throw new InvalidOperationException($"Δεν επιτρέπεται αλλαγή τύπου από {field.FieldType} σε {newType}.");
        }

        field.FieldType = newType;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetFieldDeprecatedAsync(int fieldId, bool isDeprecated, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var field = await GetDraftFieldAsync(db, fieldId, cancellationToken);
        field.IsDeprecated = isDeprecated;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SwapFieldDisplayOrderAsync(int fieldId, int otherFieldId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var field = await GetDraftFieldAsync(db, fieldId, cancellationToken);
        var other = await GetDraftFieldAsync(db, otherFieldId, cancellationToken);

        (field.DisplayOrder, other.DisplayOrder) = (other.DisplayOrder, field.DisplayOrder);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task PublishAsync(int draftTemplateId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var template = await db.FormTemplates.SingleOrDefaultAsync(t => t.Id == draftTemplateId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε πρότυπο με Id {draftTemplateId}."));

        if (template.State != FormTemplateState.Draft)
        {
            throw new InvalidOperationException("Μόνο ένα πρότυπο σε κατάσταση Πρόχειρο μπορεί να δημοσιευτεί.");
        }

        template.State = FormTemplateState.Published;
        template.PublishedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    // DisplayOrder is the field order everywhere it matters — the entry form, the admin grid, the
    // copy into a new draft — and a plain Include returns rows in whatever order SQL Server hands
    // back, which is insertion order. Ordering here rather than at each call site: a caller that
    // forgets is not a crash, it is an admin pressing the up arrow and watching nothing move.
    internal static Task<FormTemplate?> QueryLatestPublishedAsync(DocProDbContext db, int? documentTypeId, CancellationToken cancellationToken) =>
        db.FormTemplates
            .Include(t => t.Fields.OrderBy(f => f.DisplayOrder))
            .Where(t => t.DocumentTypeId == documentTypeId && t.State == FormTemplateState.Published)
            .OrderByDescending(t => t.Version)
            .FirstOrDefaultAsync(cancellationToken);

    internal static Task<FormTemplate?> QueryCurrentDraftAsync(DocProDbContext db, int? documentTypeId, CancellationToken cancellationToken) =>
        db.FormTemplates
            .Include(t => t.Fields.OrderBy(f => f.DisplayOrder))
            .SingleOrDefaultAsync(t => t.DocumentTypeId == documentTypeId && t.State == FormTemplateState.Draft, cancellationToken);

    private static async Task<FieldDefinition> GetDraftFieldAsync(DocProDbContext db, int fieldId, CancellationToken cancellationToken)
    {
        var field = await db.FieldDefinitions.SingleOrDefaultAsync(f => f.Id == fieldId, cancellationToken)
            ?? throw new InvalidOperationException($"Δεν βρέθηκε πεδίο με Id {fieldId}.");

        var templateState = await db.FormTemplates
            .Where(t => t.Id == field.TemplateId)
            .Select(t => t.State)
            .SingleAsync(cancellationToken);

        return templateState != FormTemplateState.Draft
            ? throw new InvalidOperationException("Το πεδίο ανήκει σε δημοσιευμένο πρότυπο και δεν μπορεί να τροποποιηθεί.")
            : field;
    }
}
