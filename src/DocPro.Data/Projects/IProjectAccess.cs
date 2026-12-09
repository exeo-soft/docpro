using System.Security.Claims;

namespace DocPro.Data.Projects;

/// <summary>
/// Who may open which project (spec §4.1): an Administrator any project, active or not; anyone
/// else only active projects they are a member of. Checked on every navigation, never cached, so a
/// removed member loses access at their next click.
/// </summary>
public interface IProjectAccess
{
    Task<ProjectSummary?> FindAccessibleAsync(ClaimsPrincipal user, string slug, CancellationToken cancellationToken = default);

    Task<bool> CanAccessAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default);

    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<ProjectSummary>> ListAccessibleAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where signing in should land (spec §5.6): the only active accessible project, else the last
    /// one opened if still accessible and active, else null — show the picker.
    /// </summary>
    Task<ProjectSummary?> GetLandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>Records <paramref name="projectId"/> as the user's last project. No-op when it already is.</summary>
    Task RememberAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default);
}
