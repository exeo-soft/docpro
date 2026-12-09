using System.Security.Claims;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.Components;

namespace DocPro.Web.Components.Layout;

/// <summary>
/// The project the current address points into, for the statically rendered layout (menu, banner).
/// Scoped to the request and cached, so the menu and the banner share one lookup.
/// </summary>
internal sealed class LayoutProject(NavigationManager navigation, IServiceScopeFactory scopeFactory)
{
    private Task<LayoutProjectState?>? _state;

    public Task<LayoutProjectState?> GetAsync(ClaimsPrincipal user) => _state ??= LoadAsync(user);

    /// <summary>"p/{slug}/…" → slug; anything else → null.</summary>
    internal static string? SlugOf(string baseRelativePath)
    {
        var path = baseRelativePath.Split('?', '#')[0];
        if (!path.StartsWith("p/", StringComparison.Ordinal))
        {
            return null;
        }

        var rest = path[2..];
        var end = rest.IndexOf('/', StringComparison.Ordinal);
        var slug = end < 0 ? rest : rest[..end];
        return slug.Length == 0 ? null : Uri.UnescapeDataString(slug);
    }

    private async Task<LayoutProjectState?> LoadAsync(ClaimsPrincipal user)
    {
        if (SlugOf(navigation.ToBaseRelativePath(navigation.Uri)) is not { } slug)
        {
            return null;
        }

        // Its own scope, so its own IProjectContext and contexts: the renderer runs the layout's
        // OnInitializedAsync concurrently with the page's (see the comment NavMenu has always had).
        await using var scope = scopeFactory.CreateAsyncScope();
        var project = await scope.ServiceProvider.GetRequiredService<IProjectAccess>().FindAccessibleAsync(user, slug);
        if (project is null)
        {
            return null;
        }

        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(project.Id);
        var enabled = await scope.ServiceProvider.GetRequiredService<IProjectSettingsService>().GetAsync("Omeka", "Enabled");
        return new LayoutProjectState(project, string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase));
    }
}
