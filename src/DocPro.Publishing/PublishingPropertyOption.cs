namespace DocPro.Publishing;

/// <summary>One property offered by the publishing target for field mapping (PLAN.md §6.4 step 5) — never hardcoded, always fetched live.</summary>
public sealed record PublishingPropertyOption(string Term, string PropertyId, string Label)
{
    /// <summary>
    /// The vocabulary prefix of <see cref="Term"/> — "dcterms" for a term like "dcterms:title".
    /// Empty when the term carries no prefix, which should not happen but is not worth throwing over.
    /// </summary>
    public string Prefix
    {
        get
        {
            var separator = Term.IndexOf(':');
            return separator > 0 ? Term[..separator] : string.Empty;
        }
    }

    /// <summary>
    /// Both halves of Dublin Core: the fifteen legacy "dc" elements and the "dcterms" refinement
    /// set that Omeka ships with. Lets a caller narrow a template to Dublin Core without knowing
    /// how the target happens to name its vocabularies.
    /// </summary>
    public bool IsDublinCore => Prefix is "dc" or "dcterms";

    /// <summary>
    /// Whether the resource template marks this property required. Only meaningful on a property
    /// that came from a template (<see cref="PublishingTemplateOption.Properties"/>); always false
    /// on the plain vocabulary list.
    /// </summary>
    public bool IsRequired { get; init; }

    /// <summary>
    /// The value kinds the resource template allows for this property, in the target's own naming
    /// (e.g. "literal", "uri", "customvocab:3", "numeric:timestamp"). Empty means "anything" — the
    /// template did not restrict it — and, as with <see cref="IsRequired"/>, it is always empty on
    /// the plain vocabulary list.
    /// </summary>
    public IReadOnlyList<string> DataTypes { get; init; } = [];
}
