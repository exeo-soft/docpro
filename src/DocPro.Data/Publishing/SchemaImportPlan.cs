using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;

namespace DocPro.Data.Publishing;

/// <summary>
/// What <see cref="SchemaImporter.Plan"/> decided. Changes to rows that already exist have been
/// made on the tracked entities themselves; new rows are listed here for the caller to add.
/// </summary>
internal sealed class SchemaImportPlan
{
    public List<Category> NewCategories { get; } = [];

    public List<Vocabulary> NewVocabularies { get; } = [];

    public List<DocumentType> NewDocumentTypes { get; } = [];

    public List<PublishingMapping> NewMappings { get; } = [];

    public List<FormTemplate> DraftsToDiscard { get; } = [];

    public List<PendingTemplate> NewTemplates { get; } = [];

    public SchemaImportChanges Categories { get; set; } = SchemaImportChanges.None;

    public SchemaImportChanges Vocabularies { get; set; } = SchemaImportChanges.None;

    public SchemaImportChanges DocumentTypes { get; set; } = SchemaImportChanges.None;

    public int FieldsImported { get; set; }

    public HashSet<PublishingMapping> WrittenMappings { get; } = [];

    public List<string> Warnings { get; } = [];

    /// <summary>
    /// A new form points at its document type and its select fields at their vocabularies by id
    /// only, and a type or vocabulary created by this import has none until it is saved. Call
    /// after that first save, before adding <see cref="NewTemplates"/>.
    /// </summary>
    public void BindGeneratedIds()
    {
        foreach (var pending in NewTemplates)
        {
            pending.Template.DocumentTypeId = pending.DocumentType.Id;
            foreach (var (field, vocabulary) in pending.VocabularyBindings)
                field.VocabularyId = vocabulary.Id;
        }
    }

    public SchemaImportReport ToReport(int localSchemaDocuments, int localSchemaDocumentsAlreadyPublished) => new(
        Success: true,
        ErrorMessage: null,
        Categories,
        Vocabularies,
        DocumentTypes,
        [.. NewTemplates.Select(pending => pending.DocumentType.Name)],
        FieldsImported,
        WrittenMappings.Count,
        localSchemaDocuments,
        localSchemaDocumentsAlreadyPublished,
        Warnings);
}
