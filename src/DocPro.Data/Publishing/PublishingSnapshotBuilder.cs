using System.Globalization;
using DocPro.Data.Metadata;
using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

public sealed class PublishingSnapshotBuilder(
    IDbContextFactory<DocProDbContext> dbFactory,
    IFormTemplateService formTemplateService) : IPublishingSnapshotBuilder
{
    public async Task<DocumentPublishingSnapshot> BuildAsync(int documentId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε καταχώρηση με Id {documentId}."));

        var template = await formTemplateService.GetByIdAsync(document.TemplateVersionId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε πρότυπο με Id {document.TemplateVersionId}."));

        var formValues = document.CustomData.ToFormValues([.. template.Fields.Select(field => CustomFieldSpec.From(field))]);
        var mappingsBySourceKey = await db.PublishingMappings.AsNoTracking().ToDictionaryAsync(m => m.SourceKey, StringComparer.Ordinal, cancellationToken);
        var termsByVocabularyId = await LoadTermsAsync(db, template, cancellationToken);

        var fieldValues = new List<DocumentPublishingFieldValue>();
        foreach (var field in template.Fields)
        {
            if (!mappingsBySourceKey.TryGetValue(field.Key, out var mapping))
                continue;
            if (!document.CustomData.HasValue(field.Key))
                continue;

            var values = ToStringValues(formValues.TryGetValue(field.Key, out var rawValue) ? rawValue : null);
            if (values.Count == 0)
                continue;

            if (field.VocabularyId is int vocabularyId && termsByVocabularyId.TryGetValue(vocabularyId, out var terms))
                values = [.. values.Select(code => ToPublishedText(code, terms, mapping.Language))];

            fieldValues.Add(new DocumentPublishingFieldValue(
                mapping.TargetTerm,
                mapping.TargetPropertyId,
                mapping.ValueType.ToString(),
                mapping.CustomVocabId,
                mapping.Language,
                mapping.MultiValueStrategy == MultiValueStrategy.Joined,
                values));
        }

        var itemSetExternalIds = new List<string>();

        var category = await db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == document.CategoryId, cancellationToken);
        if (category?.ExternalItemSetId is string categoryExternalId)
            itemSetExternalIds.Add(categoryExternalId);

        if (document.SubCategoryId is int subCategoryId)
        {
            var subCategory = await db.SubCategories.AsNoTracking().SingleOrDefaultAsync(sc => sc.Id == subCategoryId, cancellationToken);
            if (subCategory?.ExternalItemSetId is string subCategoryExternalId)
                itemSetExternalIds.Add(subCategoryExternalId);
        }

        return new DocumentPublishingSnapshot(document.Title, itemSetExternalIds, fieldValues, template.SourceTemplateExternalId);
    }

    /// <summary>
    /// Records hold a term's code; the target gets its text — the English one only when the
    /// mapping publishes in English and the term has one. A code with no matching term goes out
    /// as it is rather than being silently dropped from the item.
    /// </summary>
    private static string ToPublishedText(string code, Dictionary<string, VocabularyTerm> terms, string? language)
    {
        if (!terms.TryGetValue(code, out var term))
            return code;

        var inEnglish = language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return inEnglish && !string.IsNullOrWhiteSpace(term.ValueEn) ? term.ValueEn : term.ValueEl;
    }

    /// <summary>Retired terms included: a record keeps a term it chose before the term was retired.</summary>
    private static async Task<Dictionary<int, Dictionary<string, VocabularyTerm>>> LoadTermsAsync(
        DocProDbContext db, FormTemplate template, CancellationToken cancellationToken)
    {
        var wanted = template.Fields
            .Where(field => field.VocabularyId is not null)
            .Select(field => field.VocabularyId!.Value)
            .Distinct()
            .ToList();
        if (wanted.Count == 0)
            return [];

        var terms = await db.VocabularyTerms.AsNoTracking()
            .Where(term => wanted.Contains(term.VocabularyId))
            .ToListAsync(cancellationToken);

        return terms
            .GroupBy(term => term.VocabularyId)
            .ToDictionary(group => group.Key, group => group.ToDictionary(term => term.Code, StringComparer.Ordinal));
    }

    private static List<string> ToStringValues(object? value) => value switch
    {
        null => [],
        List<string> list => list,
        decimal number => [number.ToString(CultureInfo.InvariantCulture)],
        DateTime date => [date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)],
        bool flag => [flag ? "true" : "false"],
        string text => [text],
        _ => [],
    };
}
