using System.Security.Claims;
using DocPro.Data.Projects;

namespace DocPro.Web.Components.Projects;

/// <summary>
/// Entering a project page (spec §5.2): checked on every navigation, never cached, so a removed
/// member is refused at their next click. Scoped — in a circuit, the IProjectContext it sets is the
/// one every service on that page reads.
/// </summary>
internal sealed class ProjectPageGate(IProjectAccess access, IProjectContext projectContext)
{
    /// <returns>The project, or null when the user may not open it (or it does not exist — the same answer on purpose).</returns>
    public async Task<ProjectSummary?> EnterAsync(ClaimsPrincipal user, string slug, int? previousProjectId, CancellationToken cancellationToken = default)
    {
        var project = await access.FindAccessibleAsync(user, slug, cancellationToken);
        if (project is null)
        {
            return null;
        }

        projectContext.Set(project.Id);
        if (previousProjectId != project.Id)
        {
            await access.RememberAsync(user, project.Id, cancellationToken);
        }

        return project;
    }
}
