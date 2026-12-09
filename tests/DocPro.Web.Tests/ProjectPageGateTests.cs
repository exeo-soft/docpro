using System.Security.Claims;
using DocPro.Data.Projects;
using DocPro.Web.Components.Projects;
using NSubstitute;

namespace DocPro.Web.Tests;

/// <summary>Spec §5.2: what happens when a project page is entered — before the page loads anything.</summary>
public sealed class ProjectPageGateTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "cat")], "test"));
    private static readonly ProjectSummary Archive = new(4, "Αρχείο", "archive", true);

    private readonly IProjectAccess _access = Substitute.For<IProjectAccess>();
    private readonly IProjectContext _context = Substitute.For<IProjectContext>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_project_the_user_cannot_open_is_refused_before_anything_is_set()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns((ProjectSummary?)null);

        var project = await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", null, Ct);

        Assert.Null(project);
        _context.DidNotReceive().Set(Arg.Any<int>());
        await _access.DidNotReceive().RememberAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Entering_a_project_sets_it_and_remembers_it()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns(Archive);

        var project = await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", null, Ct);

        Assert.Equal(Archive, project);
        _context.Received(1).Set(4);
        await _access.Received(1).RememberAsync(User, 4, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Staying_in_the_same_project_does_not_write_the_last_project_again()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns(Archive);

        await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", previousProjectId: 4, Ct);

        _context.Received(1).Set(4);
        await _access.DidNotReceive().RememberAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
