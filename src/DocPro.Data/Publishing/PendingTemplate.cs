using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;

namespace DocPro.Data.Publishing;

/// <summary>A new form version waiting for its document type and vocabularies to have database ids.</summary>
internal sealed record PendingTemplate(
    DocumentType DocumentType,
    FormTemplate Template,
    IReadOnlyList<(FieldDefinition Field, Vocabulary Vocabulary)> VocabularyBindings);
