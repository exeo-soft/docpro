using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Projects;

/// <summary>
/// How background workers visit projects (spec §5.4): list the active ones, then one DI scope per
/// project with its <see cref="IProjectContext"/> set before anything in it resolves a DbContext.
/// </summary>
public static class ProjectScopes
{
    public static async Task<IReadOnlyList<ActiveProject>> ListActiveAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DocProDbContext>();

        // Projects is not project-scoped, so a context without a current project still sees every row.
        return await db.Projects
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Id)
            .Select(p => new ActiveProject(p.Id, p.Slug))
            .ToListAsync(cancellationToken);
    }

    public static AsyncServiceScope CreateProjectScope(this IServiceScopeFactory scopeFactory, int projectId)
    {
        var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(projectId);
        return scope;
    }
}
