using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

/// <summary>
/// What every data service gets when it asks for <see cref="IDbContextFactory{DocProDbContext}"/>.
/// Scoped, so it can read the scope's <see cref="IProjectContext"/>; the project is copied into
/// the context at creation, which pins each operation to the project it started in.
/// </summary>
public sealed class ProjectScopedDbContextFactory(
    DbContextOptions<DocProDbContext> options,
    IProjectContext projectContext) : IDbContextFactory<DocProDbContext>
{
    public DocProDbContext CreateDbContext() => new(options) { CurrentProjectId = projectContext.ProjectId };
}
