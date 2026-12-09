namespace DocPro.Data.Projects;

/// <summary>One row of the Projects page: identity, status and the setup checklist (spec §6.1).</summary>
public sealed record ProjectOverview(
    int Id,
    string Name,
    string Slug,
    bool IsActive,
    int MemberCount,
    int DocumentCount,
    bool StorageConfigured,
    bool PublishingEnabled,
    bool SchemaImported,
    string? NameEn = null);
