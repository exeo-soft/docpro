using System.Linq.Expressions;
using System.Security.Claims;
using DocPro.Data.Identity;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectAccess(IDbContextFactory<DocProDbContext> dbFactory) : IProjectAccess
{
    private static readonly Expression<Func<Project, ProjectSummary>> ToSummary =
        p => new ProjectSummary(p.Id, p.Name, p.Slug, p.IsActive, p.NameEn);

    public async Task<ProjectSummary?> FindAccessibleAsync(ClaimsPrincipal user, string slug, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).Where(p => p.Slug == slug).Select(ToSummary).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> CanAccessAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).AnyAsync(p => p.Id == projectId, cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectSummary>> ListAccessibleAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).OrderBy(p => p.Name).Select(ToSummary).ToListAsync(cancellationToken);
    }

    public async Task<ProjectSummary?> GetLandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        var active = (await ListAccessibleAsync(user, cancellationToken)).Where(p => p.IsActive).ToList();
        if (active.Count == 1)
        {
            return active[0];
        }

        if (UserId(user) is not { } userId)
        {
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var lastProjectId = await db.Users.Where(u => u.Id == userId).Select(u => u.LastProjectId).SingleOrDefaultAsync(cancellationToken);
        return active.FirstOrDefault(p => p.Id == lastProjectId);
    }

    public async Task RememberAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default)
    {
        if (UserId(user) is not { } userId)
        {
            return;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Users
            .Where(u => u.Id == userId && u.LastProjectId != projectId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastProjectId, (int?)projectId), cancellationToken);
    }

    /// <summary>Projects and ProjectMembers are not project-scoped, so this works from a context with no current project.</summary>
    private static IQueryable<Project> Accessible(DocProDbContext db, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return db.Projects.Where(_ => false);
        }

        if (user.IsInRole(DocProRoles.Administrator))
        {
            return db.Projects;
        }

        if (UserId(user) is not { } userId)
        {
            return db.Projects.Where(_ => false);
        }

        return db.Projects.Where(p => p.IsActive && db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.UserId == userId));
    }

    private static string? UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier);
}
