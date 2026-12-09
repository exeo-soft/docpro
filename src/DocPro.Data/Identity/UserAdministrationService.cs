using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Identity;

public sealed class UserAdministrationService(
    IDbContextFactory<DocProDbContext> dbFactory,
    UserManager<ApplicationUser> userManager)
    : IUserAdministrationService
{
    public async Task<IReadOnlyList<UserSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // One join instead of UserManager.GetRolesAsync per user: the page renders the whole list,
        // and an N+1 there would grow with every cataloguer the client hires.
        var rows = await (
            from user in db.Users
            join userRole in db.UserRoles on user.Id equals userRole.UserId into userRoles
            from userRole in userRoles.DefaultIfEmpty()
            join role in db.Roles on userRole.RoleId equals role.Id into roles
            from role in roles.DefaultIfEmpty()
            orderby user.Email
            select new
            {
                user.Id,
                user.Email,
                user.DisplayName,
                RoleName = role != null ? role.Name : null,
                user.LockoutEnd,
            }).ToListAsync(cancellationToken);

        return [.. rows.Select(r => new UserSummary(
            r.Id,
            r.Email ?? string.Empty,
            r.DisplayName,
            r.RoleName ?? string.Empty,
            IsDisabled: r.LockoutEnd is { } end && end > DateTimeOffset.UtcNow))];
    }

    public async Task<UserAdministrationResult> CreateAsync(
        string email, string? displayName, string role, string password, CancellationToken cancellationToken = default)
    {
        if (!DocProRoles.All.Contains(role, StringComparer.Ordinal))
        {
            return UserAdministrationResult.Failure($"Άγνωστος ρόλος '{role}'.");
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            // Admin-created accounts: there is no outbound mail (IdentityNoOpEmailSender), so an
            // unconfirmed address would simply lock the person out of their own account.
            EmailConfirmed = true,
            LockoutEnabled = true,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
        };

        var created = await userManager.CreateAsync(user, password);
        return !created.Succeeded ? ToResult(created) : ToResult(await userManager.AddToRoleAsync(user, role));
    }

    public async Task<UserAdministrationResult> UpdateAsync(
        string userId, string? displayName, string role, CancellationToken cancellationToken = default)
    {
        if (!DocProRoles.All.Contains(role, StringComparer.Ordinal))
        {
            return UserAdministrationResult.Failure($"Άγνωστος ρόλος '{role}'.");
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return UserAdministrationResult.Failure("Δεν βρέθηκε ο χρήστης.");
        }

        var currentRoles = await userManager.GetRolesAsync(user);
        var roleChanged = !currentRoles.Contains(role, StringComparer.Ordinal);
        if (roleChanged)
        {
            if (currentRoles.Contains(DocProRoles.Administrator, StringComparer.Ordinal)
                && await IsLastAdministratorAsync(userId, cancellationToken))
            {
                return UserAdministrationResult.Failure(
                    "Δεν μπορείτε να αφαιρέσετε τον ρόλο administrator από τον τελευταίο administrator.");
            }

            var removed = await userManager.RemoveFromRolesAsync(user, currentRoles);
            if (!removed.Succeeded)
            {
                return ToResult(removed);
            }

            var added = await userManager.AddToRoleAsync(user, role);
            if (!added.Succeeded)
            {
                return ToResult(added);
            }
        }

        user.DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();

        // The role travels as a claim in the sign-in cookie, so a session that is already open keeps
        // the old one until the validators re-issue it — and they only do that once the stamp moves.
        // Changing the roles alone does not move it. Both calls also save the display name.
        return ToResult(roleChanged ? await userManager.UpdateSecurityStampAsync(user) : await userManager.UpdateAsync(user));
    }

    public async Task<UserAdministrationResult> SetDisabledAsync(
        string userId, bool disabled, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return UserAdministrationResult.Failure("Δεν βρέθηκε ο χρήστης.");
        }

        if (disabled
            && await userManager.IsInRoleAsync(user, DocProRoles.Administrator)
            && await IsLastAdministratorAsync(userId, cancellationToken))
        {
            return UserAdministrationResult.Failure("Δεν μπορείτε να απενεργοποιήσετε τον τελευταίο administrator.");
        }

        var enabledResult = await userManager.SetLockoutEnabledAsync(user, enabled: true);
        if (!enabledResult.Succeeded)
        {
            return ToResult(enabledResult);
        }

        // DateTimeOffset.MaxValue is Identity's own idiom for "locked out until further notice";
        // null clears it. Nothing is deleted, so the name stays resolvable in the audit history.
        var lockoutResult = await userManager.SetLockoutEndDateAsync(user, disabled ? DateTimeOffset.MaxValue : null);
        if (!lockoutResult.Succeeded || !disabled)
        {
            return ToResult(lockoutResult);
        }

        // Lockout only stops the next sign-in. Sessions already open are ended by a new stamp: the
        // validators compare it against the one in the cookie and sign the user out on a mismatch.
        return ToResult(await userManager.UpdateSecurityStampAsync(user));
    }

    public async Task<UserAdministrationResult> ResetPasswordAsync(
        string userId, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return UserAdministrationResult.Failure("Δεν βρέθηκε ο χρήστης.");
        }

        // An admin reset goes through a freshly generated token rather than requiring the old
        // password — the whole point is that the person no longer has it.
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        return ToResult(await userManager.ResetPasswordAsync(user, token, newPassword));
    }

    private async Task<bool> IsLastAdministratorAsync(string userId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var administratorCount = await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where role.Name == DocProRoles.Administrator && userRole.UserId != userId
            select userRole.UserId).CountAsync(cancellationToken);

        return administratorCount == 0;
    }

    private static UserAdministrationResult ToResult(IdentityResult result) =>
        result.Succeeded
            ? UserAdministrationResult.Success
            : new UserAdministrationResult(Succeeded: false, [.. result.Errors.Select(e => e.Description)]);
}
