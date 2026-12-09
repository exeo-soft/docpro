using System.Security.Claims;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace DocPro.Web.Components.Projects;

/// <summary>
/// Base of every page under <c>/p/{slug}/…</c>. Sets the circuit's current project in
/// <see cref="SetParametersAsync"/> — before the page's own OnInitialized/OnParametersSet run — or
/// sends the user to the not-found page without running the page at all.
/// </summary>
public abstract class ProjectPageBase : ComponentBase
{
    [Parameter]
    public string Slug { get; set; } = string.Empty;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private ProjectPageGate Gate { get; set; } = null!;

    [Inject]
    private NavigationManager ProjectNavigation { get; set; } = null!;

    private int? _enteredProjectId;

    /// <summary>The project this page belongs to. Set before any of the page's lifecycle methods run.</summary>
    protected ProjectSummary Project { get; private set; } = null!;

    /// <summary>"/p/{slug}" — prefix every link that stays inside the project with it.</summary>
    protected string ProjectBase => $"/p/{Project.Slug}";

    public override async Task SetParametersAsync(ParameterView parameters)
    {
        parameters.TryGetValue<string>(nameof(Slug), out var incomingSlug);

        if (MustReload(_enteredProjectId, Project?.Slug, incomingSlug))
        {
            // Blazor reused this interactive instance for a navigation into a different project
            // (enhanced navigation between two pages of the same type). The instance still holds the
            // previous project's state (loaded in OnInitializedAsync) — a hard reload is the only way
            // to start the new project with a clean page instead of risking it writing stale state
            // into the new project (e.g. Save).
            ProjectNavigation.Refresh(forceReload: true);
            return;
        }

        // The cascading authentication state arrives in this same ParameterView and only reaches the
        // property through SetParameterProperties, which deliberately runs after the gate — read it
        // from here, or a first entry would see no user and refuse everyone.
        parameters.TryGetValue<Task<AuthenticationState>>(nameof(AuthenticationStateTask), out var authenticationStateTask);
        authenticationStateTask ??= AuthenticationStateTask;
        var user = authenticationStateTask is null ? new ClaimsPrincipal() : (await authenticationStateTask).User;
        var project = await Gate.EnterAsync(user, incomingSlug ?? string.Empty, _enteredProjectId);
        if (project is null)
        {
            // NavigationManager.NotFound() does nothing on an interactive per-page component.
            ProjectNavigation.NavigateTo("/not-found", replace: true);
            return;
        }

        // Only written once the gate has granted access — on refusal above, the page's parameters
        // (and Slug) are left exactly as they were.
        parameters.SetParameterProperties(this);
        _enteredProjectId = project.Id;
        Project = project;
        await base.SetParametersAsync(ParameterView.Empty);
    }

    /// <summary>
    /// Whether this already-entered instance must be thrown away with a hard reload rather than
    /// reused for <paramref name="incomingSlug"/> (spec final-review item 1). First entry
    /// (<paramref name="enteredProjectId"/> is null) and same-project re-navigation (slugs equal,
    /// case-insensitively) never require one.
    /// </summary>
    internal static bool MustReload(int? enteredProjectId, string? currentSlug, string? incomingSlug) =>
        enteredProjectId is not null && !string.Equals(currentSlug, incomingSlug, StringComparison.OrdinalIgnoreCase);
}
