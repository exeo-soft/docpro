using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Tests;

/// <summary>
/// The one place the current project crosses from DI into EF (spec §4.1): every context a scope
/// creates — through the factory or as the scoped DbContext Identity uses — carries that scope's
/// project, and two scopes never share one.
/// </summary>
public sealed class ProjectScopedDbContextFactoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ServiceProvider BuildServices() =>
        new ServiceCollection()
            .AddDocProDbContext(o => o.UseNpgsql("Host=unused;Database=unused"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    [Fact]
    public async Task Contexts_carry_the_project_of_their_scope()
    {
        await using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(7);

        await using var created = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Equal(7, created.CurrentProjectId);
        Assert.Equal(7, scope.ServiceProvider.GetRequiredService<DocProDbContext>().CurrentProjectId);
    }

    [Fact]
    public async Task A_scope_without_a_project_creates_contexts_without_one()
    {
        await using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();

        await using var created = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Null(created.CurrentProjectId);
    }

    [Fact]
    public async Task Two_scopes_keep_their_own_project()
    {
        await using var services = BuildServices();
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        first.ServiceProvider.GetRequiredService<IProjectContext>().Set(1);
        second.ServiceProvider.GetRequiredService<IProjectContext>().Set(2);

        await using var a = await first.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);
        await using var b = await second.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Equal((1, 2), (a.CurrentProjectId, b.CurrentProjectId));
    }
}
