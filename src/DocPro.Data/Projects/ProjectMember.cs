namespace DocPro.Data.Projects;

/// <summary>
/// A Cataloguer who may open a project. Administrators are never listed here — the role alone
/// opens every project (spec §1.1). Deliberately not project-scoped: it is read before any
/// project is current, to decide which one may become current.
/// </summary>
public class ProjectMember
{
    public int ProjectId { get; init; }

    public required string UserId { get; init; }
}
