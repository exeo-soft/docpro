namespace DocPro.DynamicForms;

/// <summary>
/// One selectable value in a <see cref="Vocabulary"/>. Never physically deleted — retiring a
/// term sets <see cref="IsActive"/> to false so it stops being offered on new records but keeps
/// rendering normally on records that already use it (PLAN.md §5.2).
/// </summary>
public class VocabularyTerm
{
    public int Id { get; init; }

    public int VocabularyId { get; set; }

    /// <summary>
    /// What a record stores when this term is picked (see <see cref="VocabularyTermCode"/>). Unique
    /// within its vocabulary and never changed once the term exists.
    /// </summary>
    public required string Code { get; set; }

    public required string ValueEl { get; set; }

    /// <summary>Optional: an empty English value falls back to the Greek one on screen.</summary>
    public string? ValueEn { get; set; }

    /// <summary>The value in the user's language. Computed, not stored.</summary>
    public string Label => LocalizedText.Pick(ValueEl, ValueEn);

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public string? ExternalId { get; set; }
}
