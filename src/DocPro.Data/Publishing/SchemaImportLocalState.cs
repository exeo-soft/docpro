using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;

namespace DocPro.Data.Publishing;

/// <summary>
/// Everything local a schema import reads and may change, loaded (and tracked) up front so the
/// import itself is plain in-memory work — <see cref="SchemaImporter"/> never touches the database.
/// </summary>
internal sealed class SchemaImportLocalState
{
    /// <summary>With their <see cref="Category.SubCategories"/>.</summary>
    public required List<Category> Categories { get; init; }

    /// <summary>With their <see cref="Vocabulary.Terms"/>, active or not.</summary>
    public required List<Vocabulary> Vocabularies { get; init; }

    public required List<DocumentType> DocumentTypes { get; init; }

    /// <summary>The latest published form of each type's own lineage, with its fields, keyed by <see cref="DocumentType.Id"/>.</summary>
    public required Dictionary<int, FormTemplate> LatestPublishedByType { get; init; }

    /// <summary>The open draft of each type's own lineage, keyed by <see cref="DocumentType.Id"/>.</summary>
    public required Dictionary<int, FormTemplate> DraftsByType { get; init; }

    public required List<PublishingMapping> Mappings { get; init; }

    /// <summary>Every field key in any form, any version — keys are never reused for something else.</summary>
    public required HashSet<string> FieldKeysEverUsed { get; init; }
}
