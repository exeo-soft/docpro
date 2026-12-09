namespace DocPro.DynamicForms;

/// <summary>
/// Maps one <see cref="FieldDefinition.Key"/> to a property on the publishing target (PLAN.md
/// §4.1/§6.4 step 5). Keyed by <see cref="SourceKey"/>, not a <see cref="FieldDefinition.Id"/>,
/// so the same mapping applies across every template version that reuses the key (PLAN.md §5.1).
/// A field with no row here is "Μόνο τοπικά" — local-only, never published.
/// </summary>
public class PublishingMapping
{
    public int Id { get; init; }

    public required string SourceKey { get; set; }

    public required string TargetTerm { get; set; }

    public required string TargetPropertyId { get; set; }

    public PublishingValueType ValueType { get; set; }

    /// <summary>Snapshot of the field's <see cref="Vocabulary.ExternalId"/> at mapping time, for <see cref="PublishingValueType.CustomVocab"/>. Null if the vocabulary hadn't been provisioned yet when this was saved.</summary>
    public string? CustomVocabId { get; set; }

    public string? Language { get; set; }

    public MultiValueStrategy MultiValueStrategy { get; set; }
}
