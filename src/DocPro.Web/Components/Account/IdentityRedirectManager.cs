using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using DocPro.Data;
using DocPro.Data.Identity;

namespace DocPro.Web.Components.Account;

internal sealed class IdentityRedirectManager(NavigationManager navigationManager)
{
    public const string StatusCookieName = "Identity.StatusMessage";

    private static readonly CookieBuilder StatusCookieBuilder = new()
    {
        SameSite = SameSiteMode.Strict,
        HttpOnly = true,
        IsEssential = true,
        MaxAge = TimeSpan.FromSeconds(5),
    };

    public void RedirectTo(string? uri) => navigationManager.NavigateTo(ToLocalUri(navigationManager.BaseUri, uri));

    /// <summary>
    /// Prevents open redirects: anything that does not resolve to a page of this app goes to its
    /// home page instead. Resolved first and judged afterwards, not judged as a string — the
    /// template's "is it a well-formed relative URI" check passes <c>//evil.example</c> and
    /// <c>/\evil.example</c>, and both resolve to another host. Internal for the tests.
    /// </summary>
    internal static string ToLocalUri(string baseUri, string? uri) =>
        Uri.TryCreate(new Uri(baseUri), uri ?? "", out var target)
        && target.AbsoluteUri.StartsWith(baseUri, StringComparison.OrdinalIgnoreCase)
            ? target.AbsoluteUri
            : baseUri;

    public void RedirectTo(string uri, Dictionary<string, object?> queryParameters)
    {
        var uriWithoutQuery = navigationManager.ToAbsoluteUri(uri).GetLeftPart(UriPartial.Path);
        var newUri = navigationManager.GetUriWithQueryParameters(uriWithoutQuery, queryParameters);
        RedirectTo(newUri);
    }

    public void RedirectToWithStatus(string uri, string message, HttpContext context)
    {
        context.Response.Cookies.Append(StatusCookieName, message, StatusCookieBuilder.Build(context));
        RedirectTo(uri);
    }

    private string CurrentPath => navigationManager.ToAbsoluteUri(navigationManager.Uri).GetLeftPart(UriPartial.Path);

    public void RedirectToCurrentPage() => RedirectTo(CurrentPath);

    public void RedirectToCurrentPageWithStatus(string message, HttpContext context)
        => RedirectToWithStatus(CurrentPath, message, context);

    public void RedirectToInvalidUser(UserManager<ApplicationUser> userManager, HttpContext context)
        => RedirectToWithStatus("Account/InvalidUser", $"Error: Unable to load user with ID '{userManager.GetUserId(context.User)}'.", context);
}
