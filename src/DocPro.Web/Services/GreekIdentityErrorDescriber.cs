using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;

namespace DocPro.Web.Services;

/// <summary>
/// Greek for the messages ASP.NET Core Identity writes into an IdentityResult — "Incorrect
/// password.", "Passwords must have at least one digit", "Username 'x' is already taken." — which
/// the account pages and the user administration screens show as they are. Identity ships no
/// Greek, so without this a Greek page read "Σφάλμα: Incorrect password.". The strings live in
/// Resources/Services/GreekIdentityErrorDescriber.resx, keyed by the method name; under English,
/// or for a key missing there, Identity's own text is used. Codes are never changed.
/// </summary>
public sealed class GreekIdentityErrorDescriber(IStringLocalizer<GreekIdentityErrorDescriber> localizer)
    : IdentityErrorDescriber
{
    public override IdentityError DefaultError() => Translate(base.DefaultError());

    public override IdentityError ConcurrencyFailure() => Translate(base.ConcurrencyFailure());

    public override IdentityError PasswordMismatch() => Translate(base.PasswordMismatch());

    public override IdentityError RecoveryCodeRedemptionFailed() => Translate(base.RecoveryCodeRedemptionFailed());

    public override IdentityError InvalidToken() => Translate(base.InvalidToken());

    public override IdentityError LoginAlreadyAssociated() => Translate(base.LoginAlreadyAssociated());

    public override IdentityError InvalidUserName(string? userName) => Translate(base.InvalidUserName(userName), userName);

    public override IdentityError InvalidEmail(string? email) => Translate(base.InvalidEmail(email), email);

    public override IdentityError DuplicateUserName(string userName) => Translate(base.DuplicateUserName(userName), userName);

    public override IdentityError DuplicateEmail(string email) => Translate(base.DuplicateEmail(email), email);

    public override IdentityError InvalidRoleName(string? role) => Translate(base.InvalidRoleName(role), role);

    public override IdentityError DuplicateRoleName(string role) => Translate(base.DuplicateRoleName(role), role);

    public override IdentityError UserAlreadyHasPassword() => Translate(base.UserAlreadyHasPassword());

    public override IdentityError UserLockoutNotEnabled() => Translate(base.UserLockoutNotEnabled());

    public override IdentityError UserAlreadyInRole(string role) => Translate(base.UserAlreadyInRole(role), role);

    public override IdentityError UserNotInRole(string role) => Translate(base.UserNotInRole(role), role);

    public override IdentityError PasswordTooShort(int length) => Translate(base.PasswordTooShort(length), length);

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Translate(base.PasswordRequiresUniqueChars(uniqueChars), uniqueChars);

    public override IdentityError PasswordRequiresNonAlphanumeric() => Translate(base.PasswordRequiresNonAlphanumeric());

    public override IdentityError PasswordRequiresDigit() => Translate(base.PasswordRequiresDigit());

    public override IdentityError PasswordRequiresLower() => Translate(base.PasswordRequiresLower());

    public override IdentityError PasswordRequiresUpper() => Translate(base.PasswordRequiresUpper());

    // Identity's error codes match the method names, so the code doubles as the resource key.
    private IdentityError Translate(IdentityError error, params object?[] arguments)
    {
        if (string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "el", StringComparison.Ordinal))
        {
            var translated = localizer[error.Code, arguments!];
            if (!translated.ResourceNotFound)
            {
                error.Description = translated.Value;
            }
        }

        return error;
    }
}
