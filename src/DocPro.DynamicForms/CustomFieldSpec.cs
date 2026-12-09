namespace DocPro.DynamicForms;

/// <summary>
/// An admin-defined field, frozen out of the <see cref="FieldDefinition"/> the record is pinned to.
/// <para>
/// A copy rather than the row itself, for two reasons. The row is mutable and belongs to the
/// template designer, while everyone downstream — the renderer, the validator, the publisher —
/// only reads it. And <see cref="FieldSpec.Rules"/> has to be parsed from text: doing that once
/// per schema instead of once per pass is the whole reason this type exists.
/// </para>
/// </summary>
public sealed record CustomFieldSpec : FieldSpec
{
    public required string LabelEl { get; init; }

    public string? LabelEn { get; init; }

    /// <summary>The label in the user's language, falling back to Greek.</summary>
    public string Label => LocalizedText.Pick(LabelEl, LabelEn);

    public FieldType FieldType { get; init; }

    public bool IsDeprecated { get; init; }

    public string? GroupName { get; init; }

    public string? GroupNameEn { get; init; }

    public int? VocabularyId { get; init; }

    /// <summary>
    /// Every term of the field's vocabulary, retired ones included so that a record holding one
    /// still shows its label; <see cref="OfferedTerms"/> narrows them to what can be picked. Empty
    /// for a field that is not vocabulary-backed — and also for one whose vocabulary was not
    /// loaded, which is why a SingleSelect with no terms renders as an empty list, not an error.
    /// </summary>
    public IReadOnlyList<VocabularyTerm> Terms { get; init; } = [];

    /// <summary>The active terms, plus any retired ones the record already holds.</summary>
    /// <param name="heldCodes">The term codes currently stored on the record.</param>
    public IReadOnlyList<VocabularyTerm> OfferedTerms(IEnumerable<string> heldCodes)
    {
        var held = heldCodes.ToHashSet(StringComparer.Ordinal);
        return [.. Terms.Where(term => term.IsActive || held.Contains(term.Code))];
    }

    /// <summary>
    /// A deprecated field is still shown, read-only, when the record has a value for it
    /// (PLAN.md §5.2) — but it is no longer offered, so it can no longer be demanded.
    /// </summary>
    public override bool IsOffered => !IsDeprecated;

    public static CustomFieldSpec From(FieldDefinition definition, IReadOnlyList<VocabularyTerm>? terms = null) => new()
    {
        Key = definition.Key,
        LabelEl = definition.LabelEl,
        LabelEn = definition.LabelEn,
        FieldType = definition.FieldType,
        IsRequired = definition.IsRequired,
        IsDeprecated = definition.IsDeprecated,
        DisplayOrder = definition.DisplayOrder,
        ColumnSpan = definition.ColumnSpan,
        GroupName = definition.GroupName,
        GroupNameEn = definition.GroupNameEn,
        VocabularyId = definition.VocabularyId,
        Terms = terms ?? [],
        Rules = FieldRules.Parse(definition.ValidationJson),
    };
}
