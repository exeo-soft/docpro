using DocPro.DynamicForms;

namespace DocPro.Data.Publishing;

/// <summary>
/// One property of a resource template, as the selection screen offers it.
/// <see cref="IsRequired"/> fields — required by the target itself — are always imported with
/// their template and cannot be unchecked. <see cref="Prefix"/> is the property's vocabulary
/// ("dcterms", "bibo", or one the target's admin imported), which is what tells Dublin Core
/// from custom — the label cannot, since a template may relabel any property.
/// </summary>
/// <param name="VocabularyExternalId">The text vocab a select field would offer; null when the field stays text.</param>
/// <param name="ReferencedVocabularyIds">
/// Every custom vocab the property accepts, text or not. Checking the field imports all of them,
/// so the screen shows them locked on.
/// </param>
public sealed record SchemaImportFieldChoice(
    string Term,
    string Label,
    string Prefix,
    bool IsDublinCore,
    bool IsRequired,
    FieldType FieldType,
    string? VocabularyExternalId,
    IReadOnlyList<string> ReferencedVocabularyIds,
    SchemaImportChoiceState State);
