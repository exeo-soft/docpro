using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace DocPro.Web.Tests;

/// <summary>
/// The headers every response carries. Run through a real pipeline rather than against the
/// middleware's internals, because what matters is what reaches the browser — including that a
/// response which chose its own policy keeps it.
/// </summary>
public sealed class SecurityHeadersTests
{
    [Fact]
    public async Task A_page_gets_a_content_security_policy_that_only_trusts_this_origin()
    {
        using var response = await GetAsync("/");

        var policy = Directives(Assert.Single(response.Headers.GetValues("Content-Security-Policy")));

        Assert.Equal("'self'", policy["default-src"]);
        Assert.Equal("'none'", policy["object-src"]);
        Assert.Equal("'self'", policy["base-uri"]);
        Assert.Equal("'self'", policy["form-action"]);
        Assert.Equal("'self'", policy["frame-ancestors"]);
        Assert.StartsWith("'self' 'nonce-", policy["script-src"], StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", policy["script-src"], StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", policy["script-src"], StringComparison.Ordinal);
    }

    /// <summary>The page hands the nonce to the inline import map; the header has to name the same one.</summary>
    [Fact]
    public async Task The_nonce_the_page_renders_is_the_one_the_policy_allows()
    {
        using var response = await GetAsync("/");

        var nonce = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var policy = Directives(Assert.Single(response.Headers.GetValues("Content-Security-Policy")));

        Assert.False(string.IsNullOrEmpty(nonce));
        Assert.Equal($"'self' 'nonce-{nonce}'", policy["script-src"]);
    }

    [Fact]
    public async Task Each_response_gets_a_fresh_nonce()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = await StartAsync();
        var client = host.GetTestClient();

        var first = await client.GetStringAsync("/", ct);
        var second = await client.GetStringAsync("/", ct);

        Assert.NotEqual(first, second, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("X-Content-Type-Options", "nosniff")]
    [InlineData("X-Frame-Options", "SAMEORIGIN")]
    [InlineData("Referrer-Policy", "strict-origin-when-cross-origin")]
    public async Task A_response_carries_the_fixed_hardening_headers(string header, string expected)
    {
        using var response = await GetAsync("/");

        Assert.Equal(expected, Assert.Single(response.Headers.GetValues(header)));
    }

    [Fact]
    public async Task Browser_features_the_app_never_uses_are_switched_off()
    {
        using var response = await GetAsync("/");

        var permissions = Assert.Single(response.Headers.GetValues("Permissions-Policy"));

        Assert.Contains("camera=()", permissions, StringComparison.Ordinal);
        Assert.Contains("microphone=()", permissions, StringComparison.Ordinal);
        Assert.Contains("geolocation=()", permissions, StringComparison.Ordinal);
    }

    /// <summary><c>/files</c> sets a stricter policy of its own for the bytes it serves.</summary>
    [Fact]
    public async Task A_response_that_set_its_own_policy_keeps_it()
    {
        using var response = await GetAsync("/own-policy");

        Assert.Equal("sandbox", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    /// <summary>
    /// Headers set before the endpoint runs would be wiped by UseExceptionHandler's re-execute;
    /// the error page needs the policy as much as any other page.
    /// </summary>
    [Fact]
    public async Task The_error_page_still_gets_the_headers()
    {
        using var response = await GetAsync("/throws");

        Assert.Equal(500, (int)response.StatusCode);
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
    }

    /// <summary>
    /// The way back if a deployment finds something the policy breaks: report, don't block — except
    /// frame-ancestors. Program.cs turns off the header Blazor would otherwise send for it, and with
    /// WebSocket compression on, a circuit that another site can frame is an attack of its own.
    /// </summary>
    [Fact]
    public async Task In_report_only_mode_only_framing_stays_enforced()
    {
        using var response = await GetAsync("/", new SecurityHeadersOptions { ContentSecurityPolicyReportOnly = true });

        var reported = Directives(Assert.Single(response.Headers.GetValues("Content-Security-Policy-Report-Only")));
        Assert.StartsWith("'self' 'nonce-", reported["script-src"], StringComparison.Ordinal);
        Assert.Equal("frame-ancestors 'self'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    /// <summary>Hot reload's WebSocket listens on its own port, which <c>'self'</c> does not cover.</summary>
    [Fact]
    public async Task Local_development_connections_are_allowed_only_when_asked_for()
    {
        using var strict = await GetAsync("/");
        using var development = await GetAsync("/", new SecurityHeadersOptions { AllowLocalDevelopmentConnections = true });

        Assert.Equal("'self'", Directives(strict.Headers.GetValues("Content-Security-Policy").Single())["connect-src"]);
        Assert.Contains("wss://localhost:*", Directives(development.Headers.GetValues("Content-Security-Policy").Single())["connect-src"], StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> GetAsync(string path, SecurityHeadersOptions? options = null)
    {
        using var host = await StartAsync(options);
        return await host.GetTestClient().GetAsync(path, TestContext.Current.CancellationToken);
    }

    private static async Task<WebApplication> StartAsync(SecurityHeadersOptions? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();

        var app = builder.Build();
        app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("error")));
        app.UseDocProSecurityHeaders(options ?? new SecurityHeadersOptions());

        app.MapGet("/", (HttpContext context) => SecurityHeaders.GetNonce(context));
        app.MapGet("/own-policy", (HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = "sandbox";
            return "bytes";
        });
        app.MapGet("/throws", string () => throw new InvalidOperationException("boom"));

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static Dictionary<string, string> Directives(string policy) =>
        policy.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(directive => directive.Split(' ', 2))
            .ToDictionary(parts => parts[0], parts => parts.Length > 1 ? parts[1] : "", StringComparer.Ordinal);
}
