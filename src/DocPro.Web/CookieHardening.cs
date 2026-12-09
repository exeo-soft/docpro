using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DocPro.Web;

/// <summary>
/// The flags on the two cookies the app issues itself: Identity's sign-in cookie and antiforgery's.
/// </summary>
/// <remarks>
/// Secure is Always outside Development, so neither cookie can ever leave over plain http, even on
/// the one request before the HTTPS redirect. Development keeps SameAsRequest because the http
/// launch profile serves plain http on localhost, and antiforgery refuses to run at all when its
/// cookie is Always-secure and the request is not. The same refusal would hit a deployment behind a
/// TLS-terminating proxy without UseForwardedHeaders — but UseHttpsRedirection already rules that
/// setup out (it would redirect forever), so this adds no new constraint.
/// </remarks>
internal static class CookieHardening
{
    /// <summary>
    /// A working day. Sliding, so it is measured from the last request rather than the sign-in, and
    /// someone cataloguing all day is never signed out mid-record. "Remember me" used to mean a
    /// fortnight — long on an office PC that the next shift also uses.
    /// </summary>
    private static readonly TimeSpan SignInLifetime = TimeSpan.FromHours(8);

    public static void ConfigureSignInCookie(CookieAuthenticationOptions options, bool isDevelopment)
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = SecurePolicy(isDevelopment);

        // Lax, not Strict: Strict drops the cookie on any navigation that arrives from another site —
        // a link to a record in an email would open on the login page of an already signed-in user.
        // Lax still keeps it off cross-site POSTs, which is what CSRF needs.
        options.Cookie.SameSite = SameSiteMode.Lax;

        options.ExpireTimeSpan = SignInLifetime;
        options.SlidingExpiration = true;
    }

    public static void ConfigureAntiforgery(AntiforgeryOptions options, bool isDevelopment) =>
        options.Cookie.SecurePolicy = SecurePolicy(isDevelopment);

    private static CookieSecurePolicy SecurePolicy(bool isDevelopment) =>
        isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
}
