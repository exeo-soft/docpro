using DocPro.DynamicForms;

namespace DocPro.Data.Projects;

/// <summary>
/// A collection catalogued inside this deployment, with its own publishing target, storage and
/// schema. <see cref="IsActive"/> false hides it from the picker and stops
/// the workers while keeping every record; an administrator can also delete the project outright,
/// with its data, through <c>ProjectAdministrationService.DeleteAsync</c> (spec §6.1).
/// </summary>
public class Project
{
    public int Id { get; init; }

    public required string Name { get; set; }

    /// <summary>Optional English name; the screens fall back to the Greek <see cref="Name"/>.</summary>
    public string? NameEn { get; set; }

    /// <summary>The name in the user's language. Computed, not stored.</summary>
    public string DisplayName => LocalizedText.Pick(Name, NameEn);

    /// <summary>The URL segment, <c>/p/{slug}/…</c>. Fixed once created so links and bookmarks never break.</summary>
    public required string Slug { get; init; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; init; }

    public string? CreatedBy { get; init; }
}
