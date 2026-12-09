namespace DocPro.DynamicForms;

/// <summary>
/// One version of the cataloguing form (PLAN.md §4.1/§5). Published rows are immutable — a new
/// round of edits opens a new Draft row instead of mutating a Published one, so a
/// <c>Document.TemplateVersionId</c> always points at a frozen snapshot.
/// </summary>
public class FormTemplate
{
    public int Id { get; init; }

    public required string Name { get; set; }

    public int Version { get; set; }

    public FormTemplateState State { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>
    /// The document type this lineage of versions belongs to. Null is the single instance-wide
    /// lineage every template had before forms became per-type — kept so records pinned to it still
    /// render, and as the fallback for a type that has no form of its own yet.
    /// </summary>
    public int? DocumentTypeId { get; set; }

    /// <summary>
    /// The publishing target's resource template this version was imported from (PLAN.md §6.5).
    /// Null means a local schema — records pinned to it keep working in DocPro but are never sent
    /// to the target. This, not anything on the record, is the publishing gate.
    /// </summary>
    public string? SourceTemplateExternalId { get; set; }

    public IList<FieldDefinition> Fields { get; init; } = [];
}
