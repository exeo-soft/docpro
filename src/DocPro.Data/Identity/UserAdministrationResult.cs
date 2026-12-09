namespace DocPro.Data.Identity;

/// <summary>
/// Outcome of an administrative user operation. Identity hands back a list of validation errors
/// (weak password, duplicate email, …) rather than throwing, so this mirrors that instead of
/// forcing every caller into a try/catch.
/// </summary>
public sealed record UserAdministrationResult(bool Succeeded, IReadOnlyList<string> Errors)
{
    public static UserAdministrationResult Success { get; } = new(Succeeded: true, []);

    public static UserAdministrationResult Failure(params string[] errors) => new(Succeeded: false, errors);
}
