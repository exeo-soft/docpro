using System.Security.Cryptography;

namespace DocPro.Web;

/// <summary>
/// The response headers that tell the browser what this app will never do, so that a script
/// injected into a page has nowhere to load from and nothing to talk to.
/// </summary>
/// <remarks>
/// <para>
/// <c>script-src</c> is the part that carries weight: only files from this origin, plus the one
/// inline script the framework writes — the <c>ImportMap</c> — which carries a nonce minted per
/// response (<see cref="GetNonce"/>). No <c>'unsafe-inline'</c>, no <c>'unsafe-eval'</c>.
/// </para>
/// <para>
/// <c>style-src</c> does allow inline styles. Blazor and MudBlazor both write <c>style</c>
/// attributes as they render (popover positions, column widths, the viewer's zoom and rotation), and
/// there is no nonce for an attribute. A style cannot run code, so this is the standard trade-off.
/// </para>
/// <para>
/// The headers are written as the response starts rather than on the way in, because
/// UseExceptionHandler clears the response headers before it re-executes into /Error, and the error
/// page needs them as much as any other. A response that already chose its own policy — /files
/// does, for the bytes it serves — keeps it.
/// </para>
/// </remarks>
internal static class SecurityHeaders
{
    private static readonly object NonceKey = new();

    private const string FrameAncestors = "frame-ancestors 'self'";

    /// <summary>
    /// The features a cataloguing screen has no use for. Passkeys (publickey-credentials-*) are
    /// left at the browser's default, which already limits them to this origin.
    /// </summary>
    private const string PermissionsPolicy =
        "camera=(), microphone=(), geolocation=(), payment=(), usb=(), serial=(), bluetooth=(), "
        + "magnetometer=(), gyroscope=(), accelerometer=()";

    public static IApplicationBuilder UseDocProSecurityHeaders(this IApplicationBuilder app, SecurityHeadersOptions options) =>
        app.Use((context, next) =>
        {
            // Kept if the pipeline runs again for the same request (the /Error re-execute), so the
            // page and the header never disagree.
            if (context.Items[NonceKey] is not string nonce)
            {
                nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                context.Items[NonceKey] = nonce;
            }

            context.Response.OnStarting(() =>
            {
                Apply(context.Response.Headers, nonce, options);
                return Task.CompletedTask;
            });

            return next(context);
        });

    /// <summary>The nonce this response's policy allows — for the inline <c>ImportMap</c> script.</summary>
    public static string GetNonce(HttpContext context) =>
        context.Items[NonceKey] as string
        ?? throw new InvalidOperationException("UseDocProSecurityHeaders has not run for this request.");

    private static void Apply(IHeaderDictionary headers, string nonce, SecurityHeadersOptions options)
    {
        if (!headers.ContainsKey("Content-Security-Policy") && !headers.ContainsKey("Content-Security-Policy-Report-Only"))
        {
            if (options.ContentSecurityPolicyReportOnly)
            {
                headers["Content-Security-Policy-Report-Only"] = ContentSecurityPolicy(nonce, options);

                // Never only reported: Program.cs turns off the frame-ancestors header Blazor sends on
                // its own because this policy carries it, and with WebSocket compression on, a circuit
                // another site can frame is open to attack.
                headers.ContentSecurityPolicy = FrameAncestors;
            }
            else
            {
                headers.ContentSecurityPolicy = ContentSecurityPolicy(nonce, options);
            }
        }

        headers.XContentTypeOptions = "nosniff";

        // frame-ancestors says the same to every current browser; this is for the ones that predate it.
        // SAMEORIGIN, not DENY: the viewer shows PDFs from /files in an iframe of our own.
        headers.XFrameOptions = "SAMEORIGIN";

        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = PermissionsPolicy;
    }

    private static string ContentSecurityPolicy(string nonce, SecurityHeadersOptions options)
    {
        // 'self' covers the circuit's WebSocket on the same host and port.
        var connectSources = options.AllowLocalDevelopmentConnections
            ? "'self' ws://localhost:* wss://localhost:* http://localhost:* https://localhost:*"
            : "'self'";

        return string.Join("; ",
            "default-src 'self'",
            $"script-src 'self' 'nonce-{nonce}'",
            "style-src 'self' 'unsafe-inline'",
            // data: for inline SVG icons used by stylesheets.
            "img-src 'self' data:",
            "font-src 'self' data:",
            $"connect-src {connectSources}",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            FrameAncestors);
    }
}
