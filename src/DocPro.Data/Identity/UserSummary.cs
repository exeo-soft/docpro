namespace DocPro.Data.Identity;

/// <summary>One row of the user list: exactly one <see cref="DocProRoles"/> per user (PLAN.md §4.3).</summary>
public sealed record UserSummary(string Id, string Email, string? DisplayName, string Role, bool IsDisabled);
