namespace DocPro.Data.Identity;

/// <summary>
/// Administrator-only management of cataloguer accounts. Self-registration is off (PLAN.md Phase 1),
/// so this is the only way a second person ever gets into the system.
/// </summary>
public interface IUserAdministrationService
{
    Task<IReadOnlyList<UserSummary>> ListAsync(CancellationToken cancellationToken = default);

    Task<UserAdministrationResult> CreateAsync(string email, string? displayName, string role, string password, CancellationToken cancellationToken = default);

    Task<UserAdministrationResult> UpdateAsync(string userId, string? displayName, string role, CancellationToken cancellationToken = default);

    /// <summary>Disabling is a permanent lockout, not a delete — the account name stays readable in the audit history.</summary>
    Task<UserAdministrationResult> SetDisabledAsync(string userId, bool disabled, CancellationToken cancellationToken = default);

    Task<UserAdministrationResult> ResetPasswordAsync(string userId, string newPassword, CancellationToken cancellationToken = default);
}
