using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>An independent cataloguing lookup, e.g. "Πρακτικό"/"Εγκύκλιος".</summary>
public class DocumentType
{
    public int Id { get; init; }

    public required string Name { get; set; }

    /// <summary>Optional English name; the screens fall back to the Greek <see cref="Name"/>.</summary>
    public string? NameEn { get; set; }

    /// <summary>The name in the user's language. Computed, not stored.</summary>
    public string DisplayName => LocalizedText.Pick(Name, NameEn);

    /// <summary>
    /// The publishing target's resource template this type was imported from — a
    /// record shape, not an item set: an item set groups records, a template says what they contain.
    /// </summary>
    public string? ExternalTemplateId { get; set; }

    /// <summary>
    /// No longer offered for new records because the publishing target stopped listing its template.
    /// Never deleted: records of this type keep pointing at it.
    /// </summary>
    public bool IsRetired { get; set; }
}
