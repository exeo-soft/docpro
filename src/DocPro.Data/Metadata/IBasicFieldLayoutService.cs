namespace DocPro.Data.Metadata;

/// <summary>
/// The admin-managed layout of the entry screen's built-in fields. Unlike a form template this is
/// not versioned or published: there is no data migration to worry about — moving a field does not
/// touch a single record — so a change takes effect the next time the entry screen is opened.
/// </summary>
public interface IBasicFieldLayoutService
{
    /// <summary>
    /// Every field of <see cref="BasicFieldCatalog"/> exactly once, in display order. Never empty
    /// and never partial: a stored layout written before a field existed still yields all of them.
    /// </summary>
    Task<IReadOnlyList<BasicFieldLayout>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the whole layout. The list is normalised first — spans clamped, mandatory fields
    /// forced visible, missing keys appended — so a caller cannot store something the entry screen
    /// would then have to defend itself against.
    /// </summary>
    Task SaveAsync(IReadOnlyList<BasicFieldLayout> layout, CancellationToken cancellationToken = default);
}
