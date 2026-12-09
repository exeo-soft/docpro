using DocPro.Data.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// The «Χρήστες» admin page against Identity's real EF stores. What these pin down is the security
/// stamp: it is what ends sessions that are already open, and lockout or a role change on their
/// own leave it where it was.
/// </summary>
public sealed class UserAdministrationServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Password = "Pa$$w0rd-for-tests";

    private TestDatabase _database = null!;
    private ServiceProvider _services = null!;
    private AsyncServiceScope _scope;
    private UserManager<ApplicationUser> _users = null!;
    private UserAdministrationService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(UserAdministrationServiceTests));

        var services = new ServiceCollection().AddLogging();
        services.AddScoped(_ => _database.CreateDbContext());
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<DocProDbContext>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateAsyncScope();

        var roles = _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in DocProRoles.All)
            await roles.CreateAsync(new IdentityRole(role));

        _users = _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        _service = new UserAdministrationService(_database, _users);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Disabling_a_user_moves_their_security_stamp()
    {
        var (id, stampBefore) = await AddCataloguerAsync();

        var result = await _service.SetDisabledAsync(id, disabled: true, Ct);

        Assert.True(result.Succeeded);
        var stored = await StoredUserAsync(id);
        Assert.NotEqual(stampBefore, stored.SecurityStamp, StringComparer.Ordinal);
        Assert.Equal(DateTimeOffset.MaxValue, stored.LockoutEnd);
    }

    [Fact]
    public async Task Changing_a_users_role_moves_their_security_stamp()
    {
        var (id, stampBefore) = await AddCataloguerAsync();

        var result = await _service.UpdateAsync(id, "Νέο όνομα", DocProRoles.Administrator, Ct);

        Assert.True(result.Succeeded);
        var stored = await StoredUserAsync(id);
        Assert.NotEqual(stampBefore, stored.SecurityStamp, StringComparer.Ordinal);
        Assert.Equal("Νέο όνομα", stored.DisplayName);
    }

    /// <summary>Renaming someone is no reason to sign them out everywhere.</summary>
    [Fact]
    public async Task Renaming_a_user_keeps_their_security_stamp()
    {
        var (id, stampBefore) = await AddCataloguerAsync();

        var result = await _service.UpdateAsync(id, "Νέο όνομα", DocProRoles.Cataloguer, Ct);

        Assert.True(result.Succeeded);
        var stored = await StoredUserAsync(id);
        Assert.Equal(stampBefore, stored.SecurityStamp);
        Assert.Equal("Νέο όνομα", stored.DisplayName);
    }

    private async Task<(string Id, string? Stamp)> AddCataloguerAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.gr";
        Assert.True((await _service.CreateAsync(email, displayName: null, DocProRoles.Cataloguer, Password, Ct)).Succeeded);
        var user = await StoredUserAsync(email: email);
        return (user.Id, user.SecurityStamp);
    }

    /// <summary>Read through a fresh context, so it is the database answering and not the tracked copy.</summary>
    private async Task<ApplicationUser> StoredUserAsync(string? id = null, string? email = null)
    {
        await using var db = _database.CreateDbContext();
        return await db.Users.AsNoTracking().SingleAsync(u => id != null ? u.Id == id : u.Email == email, Ct);
    }
}
