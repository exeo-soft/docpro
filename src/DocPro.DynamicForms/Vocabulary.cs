namespace DocPro.DynamicForms;

/// <summary>A controlled list backing SingleSelect/MultiSelect fields (PLAN.md §4.1).</summary>
public class Vocabulary
{
    public int Id { get; init; }

    public required string Name { get; set; }

    /// <summary>Optional English name; the screens fall back to the Greek <see cref="Name"/>.</summary>
    public string? NameEn { get; set; }

    /// <summary>The name in the user's language. Computed, not stored.</summary>
    public string DisplayName => LocalizedText.Pick(Name, NameEn);

    /// <summary>The matching term list's id in the publishing target (e.g. an Omeka custom vocab), if any.</summary>
    public string? ExternalId { get; set; }

    public IList<VocabularyTerm> Terms { get; init; } = [];
}
