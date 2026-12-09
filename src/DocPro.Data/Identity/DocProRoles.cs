namespace DocPro.Data.Identity;

/// <summary>
/// The system's two roles. No approval workflow — cataloguing has to be fast and
/// must not wait on human oversight (PLAN.md D14).
/// </summary>
public static class DocProRoles
{
    /// <summary>Cataloguer: creates, edits and publishes records.</summary>
    public const string Cataloguer = "Cataloguer";

    /// <summary>Administrator: everything a cataloguer can do, plus settings, fields and users.</summary>
    public const string Administrator = "Administrator";

    public static readonly IReadOnlyList<string> All = [Cataloguer, Administrator];
}
