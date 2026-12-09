using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace DocPro.Web.Tests;

public sealed class CookieHardeningTests
{
    [Fact]
    public void Outside_development_the_sign_in_cookie_never_travels_over_plain_http()
    {
        var options = new CookieAuthenticationOptions();

        CookieHardening.ConfigureSignInCookie(options, isDevelopment: false);

        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.Cookie.SameSite);
    }

    /// <summary>
    /// "Remember me" on a shared office PC used to mean signed in for a fortnight. Sliding, so a
    /// cataloguer at work all day is never thrown out mid-record.
    /// </summary>
    [Fact]
    public void A_sign_in_lasts_a_working_day_since_the_last_request()
    {
        var options = new CookieAuthenticationOptions();

        CookieHardening.ConfigureSignInCookie(options, isDevelopment: false);

        Assert.Equal(TimeSpan.FromHours(8), options.ExpireTimeSpan);
        Assert.True(options.SlidingExpiration);
    }

    /// <summary>Its default is <see cref="CookieSecurePolicy.None"/> — never marked Secure.</summary>
    [Fact]
    public void Outside_development_the_antiforgery_cookie_is_secure_too()
    {
        var options = new AntiforgeryOptions();

        CookieHardening.ConfigureAntiforgery(options, isDevelopment: false);

        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
    }

    /// <summary>
    /// The http launch profile (and the run-docpro-web driver) serve plain http on localhost, where
    /// antiforgery refuses outright to issue an Always-secure cookie.
    /// </summary>
    [Fact]
    public void In_development_both_follow_the_request()
    {
        var signIn = new CookieAuthenticationOptions();
        var antiforgery = new AntiforgeryOptions();

        CookieHardening.ConfigureSignInCookie(signIn, isDevelopment: true);
        CookieHardening.ConfigureAntiforgery(antiforgery, isDevelopment: true);

        Assert.Equal(CookieSecurePolicy.SameAsRequest, signIn.Cookie.SecurePolicy);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, antiforgery.Cookie.SecurePolicy);
    }
}
