namespace DocPro.Data.Projects;

public sealed class ProjectContext : IProjectContext
{
    public int? ProjectId { get; private set; }

    public void Set(int projectId) => ProjectId = projectId;
}
