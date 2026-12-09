using Microsoft.AspNetCore.Diagnostics;

namespace DocPro.Web;

/// <summary>
/// Keeps signed-out callers away from the Blazor circuit endpoint.
/// </summary>
/// <remarks>
/// Every interactive page carries [Authorize] and every page a signed-out visitor can reach —
/// the login, the home page, not-found — renders statically, so a signed-out browser never opens
/// a circuit. The endpoint itself does not know that and accepts anyone, and each circuit holds
/// server memory for as long as it lives. A plain 401 rather than the cookie scheme's redirect to
/// the login page: the caller is blazor.web.js, not a person, and a redirect would only hand it
/// an HTML page it cannot read.
/// </remarks>
internal static class CircuitAccess
{
    /// <summary>Where AddInteractiveServerRenderMode maps the hub — negotiate, connect and disconnect all live under it.</summary>
    private const string CircuitPath = "/_blazor";

    public static IApplicationBuilder UseDocProCircuitRequiresSignIn(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(CircuitPath, StringComparison.OrdinalIgnoreCase)
                && context.User.Identity?.IsAuthenticated != true)
            {
                // Left on, UseStatusCodePagesWithReExecute would re-run this bodiless 401 as a POST
                // to /not-found, and antiforgery would answer that with a 400.
                if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
                {
                    statusCodePages.Enabled = false;
                }

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            return next(context);
        });
}
