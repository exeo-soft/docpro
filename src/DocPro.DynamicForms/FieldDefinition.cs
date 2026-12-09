namespace DocPro.DynamicForms;

/// <summary>
/// Display instructions for one field of a <see cref="FormTemplate"/> (PLAN.md §4.1). This is
/// never the owner of a document's data — values live in the document's own JSON, keyed by
/// <see cref="Key"/> (PLAN.md §5.1). Deleting this row never touches that data.
/// </summary>
public class FieldDefinition
{
    /// <summary>A row of the rendered form is this many columns wide.</summary>
    public const int MaxColumnSpan = 4;

    /// <summary>Half a row — what every field got before the span became configurable.</summary>
    public const int DefaultColumnSpan = 2;

    public int Id { get; init; }

    public int TemplateId { get; set; }

    /// <summary>
    /// Never reused, even by a deprecated field (PLAN.md §5.3). Settable (not <c>init</c>) so
    /// UI edit forms can bind to it — the immutability-after-creation guarantee
    /// is a <c>FormTemplateService</c> contract (no service method ever changes an existing
    /// field's Key), not a language-level one.
    /// </summary>
    public required string Key { get; set; }

    public required string LabelEl { get; set; }

    public string? LabelEn { get; set; }

    public FieldType FieldType { get; set; }

    public bool IsRequired { get; set; }

    public bool IsSearchable { get; set; }

    /// <summary>The value stays; the field only stops being offered on new records (PLAN.md §5.2).</summary>
    public bool IsDeprecated { get; set; }

    public int DisplayOrder { get; set; }

    /// <summary>
    /// How many of the row's <see cref="MaxColumnSpan"/> columns this field occupies, so a
    /// postal code can sit at a quarter width next to a full-width description instead of every
    /// field getting the same half row. Kept in the range 1..<see cref="MaxColumnSpan"/> by a
    /// check constraint; the renderer clamps as well rather than let a stray value break the grid.
    /// </summary>
    public int ColumnSpan { get; set; } = DefaultColumnSpan;

    public string? GroupName { get; set; }

    /// <summary>English heading for <see cref="GroupName"/>; empty falls back to the Greek one.</summary>
    public string? GroupNameEn { get; set; }

    public string? ValidationJson { get; set; }

    public string? DefaultValue { get; set; }

    public int? VocabularyId { get; set; }
}
