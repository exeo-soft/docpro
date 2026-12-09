using Microsoft.AspNetCore.Localization;

namespace DocPro.Web;

/// <summary>
/// The UI language switch. A Blazor Server circuit takes its culture from the request that started
/// it, so changing language means setting the culture cookie and reloading the page — a plain GET
/// the header links to with a full page load.
/// </summary>
internal static class CultureEndpoints
{
    /// <summary>Greek first: it is the default (PLAN.md §8).</summary>
    public static readonly string[] SupportedCultures = ["el-GR", "en-US"];

    public static IEndpointRouteBuilder MapDocProCultureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/culture/{culture}", (string culture, string? returnUrl, HttpContext context) =>
        {
            var supported = SupportedCultures.FirstOrDefault(c => string.Equals(c, culture, StringComparison.OrdinalIgnoreCase));
            if (supported is null)
                return Results.BadRequest();

            context.Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(supported)),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    IsEssential = true,
                    HttpOnly = true,
                    Secure = context.Request.IsHttps,
                    SameSite = SameSiteMode.Lax,
                });

            // Only ever back into this site: taking any URL here would make the switch an open redirect.
            return Results.LocalRedirect(IsLocal(returnUrl) ? returnUrl! : "~/");
        }).AllowAnonymous();

        return endpoints;
    }

    private static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url) &&
        url[0] == '/' &&
        (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
}
