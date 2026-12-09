using System.Security.Claims;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §1.1/§4.1: who may open which project, where a sign-in lands, and how fast access goes away.</summary>
public sealed class ProjectAccessTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private ProjectAccess _access = null!;
    private int _alpha;
    private int _beta;
    private int _archived;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ProjectAccessTests));
        _alpha = _database.ProjectId;
        _beta = await _database.AddProjectAsync("beta");
        _archived = await _database.AddProjectAsync("archived", isActive: false);
        _access = new ProjectAccess(_database);

        await using var db = _database.CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "cat", UserName = "cat@example.org" },
            new ApplicationUser { Id = "admin", UserName = "admin@example.org" },
            new ApplicationUser { Id = "nobody", UserName = "nobody@example.org" });
        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = _alpha, UserId = "cat" },
            new ProjectMember { ProjectId = _archived, UserId = "cat" });
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static ClaimsPrincipal User(string id, string role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "test"));

    private static readonly ClaimsPrincipal Cataloguer = User("cat", DocProRoles.Cataloguer);
    private static readonly ClaimsPrincipal Administrator = User("admin", DocProRoles.Administrator);

    [Fact]
    public async Task An_administrator_can_open_every_project_including_inactive_ones()
    {
        var projects = await _access.ListAccessibleAsync(Administrator, Ct);

        Assert.Equal(3, projects.Count);
        Assert.True(await _access.CanAccessAsync(Administrator, _archived, Ct));
    }

    [Fact]
    public async Task A_cataloguer_sees_only_active_projects_they_belong_to()
    {
        var projects = await _access.ListAccessibleAsync(Cataloguer, Ct);

        Assert.Equal([_alpha], projects.Select(p => p.Id));
        Assert.False(await _access.CanAccessAsync(Cataloguer, _beta, Ct));
        Assert.False(await _access.CanAccessAsync(Cataloguer, _archived, Ct));
        Assert.Null(await _access.FindAccessibleAsync(Cataloguer, "beta", Ct));
        Assert.Equal(_alpha, (await _access.FindAccessibleAsync(Cataloguer, "default", Ct))?.Id);
    }

    [Fact]
    public async Task A_signed_out_visitor_sees_nothing()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.Empty(await _access.ListAccessibleAsync(anonymous, Ct));
        Assert.False(await _access.CanAccessAsync(anonymous, _alpha, Ct));
    }

    /// <summary>Review focus 1: no caching — the next check after removal already says no.</summary>
    [Fact]
    public async Task Removing_a_member_revokes_access_immediately()
    {
        Assert.True(await _access.CanAccessAsync(Cataloguer, _alpha, Ct));

        await using (var db = _database.CreateDbContext())
        {
            await db.ProjectMembers.Where(m => m.UserId == "cat" && m.ProjectId == _alpha).ExecuteDeleteAsync(Ct);
        }

        Assert.False(await _access.CanAccessAsync(Cataloguer, _alpha, Ct));
    }

    [Fact]
    public async Task Landing_goes_straight_into_a_users_only_project()
    {
        Assert.Equal(_alpha, (await _access.GetLandingAsync(Cataloguer, Ct))?.Id);
    }

    [Fact]
    public async Task Landing_returns_the_last_project_when_there_are_several()
    {
        await _access.RememberAsync(Administrator, _beta, Ct);

        Assert.Equal(_beta, (await _access.GetLandingAsync(Administrator, Ct))?.Id);
    }

    [Fact]
    public async Task Landing_shows_the_picker_when_there_are_several_and_no_last_project()
    {
        Assert.Null(await _access.GetLandingAsync(Administrator, Ct));
    }

    /// <summary>Review focus 2: a remembered project the user has since lost must not be landed in.</summary>
    [Fact]
    public async Task Landing_ignores_a_last_project_that_is_no_longer_accessible()
    {
        // Two active projects besides the one about to be lost, so the single-project shortcut
        // cannot hide a wrong answer: the only correct landing is "none — show the picker".
        var gamma = await _database.AddProjectAsync("gamma");
        await using (var db = _database.CreateDbContext())
        {
            db.ProjectMembers.AddRange(
                new ProjectMember { ProjectId = _beta, UserId = "cat" },
                new ProjectMember { ProjectId = gamma, UserId = "cat" });
            await db.SaveChangesAsync(Ct);
        }

        await _access.RememberAsync(Cataloguer, _beta, Ct);

        await using (var db = _database.CreateDbContext())
        {
            await db.ProjectMembers.Where(m => m.UserId == "cat" && m.ProjectId == _beta).ExecuteDeleteAsync(Ct);
        }

        Assert.Null(await _access.GetLandingAsync(Cataloguer, Ct));
    }

    [Fact]
    public async Task Remember_records_the_last_project_on_the_user()
    {
        await _access.RememberAsync(Cataloguer, _alpha, Ct);

        await using var db = _database.CreateDbContext();
        Assert.Equal(_alpha, await db.Users.Where(u => u.Id == "cat").Select(u => u.LastProjectId).SingleAsync(Ct));
    }
}
