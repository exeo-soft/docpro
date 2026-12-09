using DocPro.DynamicForms;
using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Marks what the target offers against what is imported, for the selection screen (PLAN.md §6.5).
/// The previous choices are not stored anywhere — they are read back from the links the last
/// import left: a linked, live category/type was checked; a field was checked if the type's
/// current form still has it active.
/// </summary>
internal static class SchemaImportCatalogBuilder
{
    public static SchemaImportCatalog Build(SchemaImportLocalState local, PublishingSchema schema)
    {
        var itemSets = schema.ItemSets.Select(itemSet => new SchemaImportItemSetChoice(itemSet.ExternalId, itemSet.Name, ItemSetState(local, itemSet.ExternalId))).ToList();

        var vocabularies = schema.Vocabularies.Select(vocabulary => new SchemaImportVocabularyChoice(
            vocabulary.ExternalId,
            vocabulary.Name,
            vocabulary.Terms.Count,
            local.Vocabularies.Any(candidate => Same(candidate.ExternalId, vocabulary.ExternalId)) ? SchemaImportChoiceState.Imported : SchemaImportChoiceState.New)).ToList();

        var templates = schema.Templates.Select(template => BuildTemplate(local, schema, template)).ToList();

        var selection = new SchemaImportSelection(
            itemSets.Where(choice => choice.State == SchemaImportChoiceState.Imported).Select(choice => choice.ExternalId).ToHashSet(StringComparer.Ordinal),
            vocabularies.Where(choice => choice.State == SchemaImportChoiceState.Imported).Select(choice => choice.ExternalId).ToHashSet(StringComparer.Ordinal),
            templates.Where(choice => choice.State == SchemaImportChoiceState.Imported).ToDictionary(
                choice => choice.ExternalId,
                IReadOnlySet<string> (choice) => choice.Fields
                    .Where(field => field.IsRequired || field.State == SchemaImportChoiceState.Imported)
                    .Select(field => field.Term)
                    .ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal));

        return new SchemaImportCatalog(itemSets, vocabularies, templates, selection);
    }

    private static SchemaImportTemplateChoice BuildTemplate(SchemaImportLocalState local, PublishingSchema schema, PublishingTemplateOption template)
    {
        var type = local.DocumentTypes.FirstOrDefault(candidate => Same(candidate.ExternalTemplateId, template.ExternalId));
        var state = type is null ? SchemaImportChoiceState.New : type.IsRetired ? SchemaImportChoiceState.Retired : SchemaImportChoiceState.Imported;

        // Which of the current form's fields stand for which term: the mapping is what links them.
        var form = type is not null ? local.LatestPublishedByType.GetValueOrDefault(type.Id) : null;
        var formFieldsByTerm = (form?.Fields ?? [])
            .Select(field => (Field: field, Mapping: local.Mappings.FirstOrDefault(mapping => Same(mapping.SourceKey, field.Key))))
            .Where(pair => pair.Mapping is not null)
            .ToLookup(pair => pair.Mapping!.TargetTerm, pair => pair.Field, StringComparer.Ordinal);

        var fields = template.Properties
            .Where(property => !SchemaImporter.IsTitle(property))
            .Select(property =>
            {
                var (fieldType, vocabularyId) = SchemaImporter.PreviewShape(property, schema.Vocabularies);
                return new SchemaImportFieldChoice(
                    property.Term,
                    property.Label,
                    property.Prefix,
                    property.IsDublinCore,
                    property.IsRequired,
                    fieldType,
                    vocabularyId,
                    [.. SchemaImporter.ReferencedVocabularyIds(property).Distinct(StringComparer.Ordinal)],
                    FieldState(formFieldsByTerm[property.Term].ToList()));
            })
            .ToList();

        return new SchemaImportTemplateChoice(template.ExternalId, template.Label, state, fields);
    }

    private static SchemaImportChoiceState FieldState(List<FieldDefinition> fields) =>
        fields.Count == 0 ? SchemaImportChoiceState.New
        : fields.Any(field => !field.IsDeprecated) ? SchemaImportChoiceState.Imported
        : SchemaImportChoiceState.Retired;

    private static SchemaImportChoiceState ItemSetState(SchemaImportLocalState local, string externalId)
    {
        var category = local.Categories.FirstOrDefault(candidate => Same(candidate.ExternalItemSetId, externalId));
        if (category is not null)
            return category.IsRetired ? SchemaImportChoiceState.Retired : SchemaImportChoiceState.Imported;

        var subCategory = local.Categories.SelectMany(candidate => candidate.SubCategories).FirstOrDefault(candidate => Same(candidate.ExternalItemSetId, externalId));
        return subCategory is null ? SchemaImportChoiceState.New
            : subCategory.IsRetired ? SchemaImportChoiceState.Retired
            : SchemaImportChoiceState.Imported;
    }

    private static bool Same(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);
}
