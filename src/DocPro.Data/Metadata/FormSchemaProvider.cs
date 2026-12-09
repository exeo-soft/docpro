using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

public sealed class FormSchemaProvider(
    IFormTemplateService formTemplateService,
    IBasicFieldLayoutService basicFieldLayoutService,
    IVocabularyService vocabularyService) : IFormSchemaProvider
{
    public async Task<FormSchema?> GetAsync(int templateVersionId, CancellationToken cancellationToken = default)
    {
        var template = await formTemplateService.GetByIdAsync(templateVersionId, cancellationToken);
        return template is null ? null : await BuildAsync(template, cancellationToken);
    }

    public async Task<FormSchema?> GetForNewRecordAsync(int? documentTypeId = null, CancellationToken cancellationToken = default)
    {
        var template = (documentTypeId is null ? null : await formTemplateService.GetLatestPublishedAsync(documentTypeId, cancellationToken))
            ?? await formTemplateService.GetLatestPublishedAsync(cancellationToken: cancellationToken);
        return template is null ? null : await BuildAsync(template, cancellationToken);
    }

    private async Task<FormSchema> BuildAsync(FormTemplate template, CancellationToken cancellationToken)
    {
        var layout = await basicFieldLayoutService.GetAsync(cancellationToken);
        var termsByVocabularyId = await LoadTermsAsync(template, cancellationToken);

        return new FormSchema(
            template.Id,
            [.. layout.Select(ToBuiltInSpec)],
            [.. template.Fields.Select(field => CustomFieldSpec.From(field, TermsFor(field, termsByVocabularyId)))]);
    }

    /// <summary>
    /// Which built-in fields are required is a rule of the code, not of the layout: the admin can
    /// move a field and hide an optional one, but cannot make the title optional.
    /// </summary>
    private static BuiltInFieldSpec ToBuiltInSpec(BasicFieldLayout field) => new()
    {
        Key = field.Key,
        IsRequired = BasicFieldCatalog.IsRequired(field.Key),
        DisplayOrder = field.DisplayOrder,
        ColumnSpan = field.ColumnSpan,
        IsVisible = field.IsVisible,
    };

    /// <summary>
    /// Only when something actually asks for a vocabulary: a template of plain text fields should
    /// not pay for a read of every controlled list in the instance.
    /// </summary>
    private async Task<Dictionary<int, IReadOnlyList<VocabularyTerm>>> LoadTermsAsync(FormTemplate template, CancellationToken cancellationToken)
    {
        var wanted = template.Fields
            .Where(field => field.VocabularyId is not null)
            .Select(field => field.VocabularyId!.Value)
            .ToHashSet();

        if (wanted.Count == 0)
        {
            return [];
        }

        var vocabularies = await vocabularyService.ListAsync(cancellationToken);

        return vocabularies
            .Where(vocabulary => wanted.Contains(vocabulary.Id))
            .ToDictionary(
                vocabulary => vocabulary.Id,
                // Retired terms too: a record that chose one before it was retired must still show
                // its label. The renderer only offers the active ones for a new choice.
                vocabulary => (IReadOnlyList<VocabularyTerm>)[.. vocabulary.Terms.OrderBy(term => term.SortOrder)]);
    }

    private static IReadOnlyList<VocabularyTerm>? TermsFor(FieldDefinition field, Dictionary<int, IReadOnlyList<VocabularyTerm>> termsByVocabularyId) =>
        field.VocabularyId is int vocabularyId && termsByVocabularyId.TryGetValue(vocabularyId, out var terms) ? terms : null;
}
