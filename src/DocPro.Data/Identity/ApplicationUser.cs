using Microsoft.AspNetCore.Identity;

namespace DocPro.Data.Identity;

/// <summary>
/// The application user. Two roles only — see <see cref="DocProRoles"/> (PLAN.md D14).
/// </summary>
public class ApplicationUser : IdentityUser
{
    /// <summary>Full name shown in the UI (for example in the toolbar).</summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// The project this user opened last, so signing in lands them back in it. No foreign key: a
    /// project they have since lost access to is simply ignored (<c>IProjectAccess.GetLandingAsync</c>).
    /// </summary>
    public int? LastProjectId { get; set; }
}
