using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>A narrower lookup within a <see cref="Category"/>.</summary>
public class SubCategory
{
    public int Id { get; init; }

    public int CategoryId { get; set; }

    public required string Name { get; set; }

    /// <summary>Optional English name; the screens fall back to the Greek <see cref="Name"/>.</summary>
    public string? NameEn { get; set; }

    /// <summary>The name in the user's language. Computed, not stored.</summary>
    public string DisplayName => LocalizedText.Pick(Name, NameEn);

    public string? ExternalItemSetId { get; set; }

    /// <summary>
    /// No longer offered for new records because the publishing target stopped listing it.
    /// Never deleted: records already classified under it keep pointing at it.
    /// </summary>
    public bool IsRetired { get; set; }
}
