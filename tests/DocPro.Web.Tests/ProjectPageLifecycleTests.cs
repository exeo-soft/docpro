using System.Security.Claims;
using DocPro.Data.Projects;
using DocPro.Web.Components.Projects;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

// BL0006 warns against the RenderTree types outside Blazor itself. A minimal Renderer is the whole
// point of this file: the repo has no component-test library, and the bug it pins only shows up when
// a real renderer supplies the cascading parameters.
#pragma warning disable BL0006

namespace DocPro.Web.Tests;

/// <summary>
/// <see cref="ProjectPageBase"/> rendered for real, as a root component with the cascading
/// authentication state the app registers — the path unit tests of the gate alone cannot see.
/// The signed-in user only reaches the base class through that cascading value, so reading it
/// before the parameters are applied turns every user into an anonymous one.
/// </summary>
public sealed class ProjectPageLifecycleTests
{
    private static readonly ProjectSummary Archive = new(4, "Αρχείο", "archive", true);

    private static readonly ClaimsPrincipal Administrator = new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "admin"), new Claim(ClaimTypes.Role, "Administrator")], "test"));

    private readonly IProjectAccess _access = Substitute.For<IProjectAccess>();
    private readonly IProjectContext _context = Substitute.For<IProjectContext>();
    private readonly RecordingNavigationManager _navigation = new();

    [Fact]
    public async Task A_signed_in_user_with_access_enters_the_project_before_the_page_initializes()
    {
        _access.FindAccessibleAsync(Arg.Is<ClaimsPrincipal>(u => u.Identity!.IsAuthenticated), "archive", Arg.Any<CancellationToken>())
            .Returns(Archive);

        var page = await RenderAsync("archive");

        Assert.Equal(Archive, page.ProjectSeenOnInitialized);
        _context.Received(1).Set(4);
        Assert.Empty(_navigation.Navigations);
    }

    [Fact]
    public async Task A_refused_user_is_sent_to_not_found_and_the_page_never_initializes()
    {
        _access.FindAccessibleAsync(Arg.Any<ClaimsPrincipal>(), "archive", Arg.Any<CancellationToken>())
            .Returns((ProjectSummary?)null);

        var page = await RenderAsync("archive");

        Assert.Null(page.ProjectSeenOnInitialized);
        Assert.Equal(["https://docpro.test/not-found"], _navigation.Navigations);
    }

    private async Task<TestProjectPage> RenderAsync(string slug)
    {
        var authentication = Substitute.For<AuthenticationStateProvider>();
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(Administrator));

        var services = new ServiceCollection()
            .AddSingleton(_access)
            .AddSingleton(_context)
            .AddSingleton<ProjectPageGate>()
            .AddSingleton<NavigationManager>(_navigation)
            .AddSingleton(authentication)
            .AddCascadingAuthenticationState()
            .BuildServiceProvider();

        await using var renderer = new TestRenderer(services);
        return await renderer.RenderAsync(slug);
    }

    private sealed class TestProjectPage : ProjectPageBase
    {
        public ProjectSummary? ProjectSeenOnInitialized { get; private set; }

        protected override void OnInitialized() => ProjectSeenOnInitialized = Project;
    }

    private sealed class RecordingNavigationManager : NavigationManager
    {
        public RecordingNavigationManager() => Initialize("https://docpro.test/", "https://docpro.test/p/archive/documents");

        public List<string> Navigations { get; } = [];

        protected override void NavigateToCore(string uri, NavigationOptions options) => Navigations.Add(ToAbsoluteUri(uri).ToString());
    }

    private sealed class TestRenderer(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task<TestProjectPage> RenderAsync(string slug) => Dispatcher.InvokeAsync(async () =>
        {
            var page = (TestProjectPage)InstantiateComponent(typeof(TestProjectPage));
            var id = AssignRootComponentId(page);
            await RenderRootComponentAsync(id, ParameterView.FromDictionary(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [nameof(ProjectPageBase.Slug)] = slug,
            }));
            return page;
        });

        protected override void HandleException(Exception exception) => throw exception;

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
}
