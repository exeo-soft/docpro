namespace DocPro.Data.Projects;

public sealed record ProjectSummary(int Id, string Name, string Slug, bool IsActive, string? NameEn = null)
{
    /// <summary>The name in the user's language, falling back to the Greek <see cref="Name"/>.</summary>
    public string DisplayName => DocPro.DynamicForms.LocalizedText.Pick(Name, NameEn);
}
