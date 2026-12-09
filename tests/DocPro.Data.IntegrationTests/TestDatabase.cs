using DocPro.Data.Projects;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Respawn;

namespace DocPro.Data.IntegrationTests;

/// <summary>Project-scoped DbContext factory backed by a real PostgreSQL test database.</summary>
public sealed class TestDatabase(string connectionString, Respawner respawner) : IDbContextFactory<DocProDbContext>
{
    public int ProjectId { get; private set; }

    public DocProDbContext CreateDbContext() => CreateDbContext(ProjectId);

    public DocProDbContext CreateDbContext(int? projectId)
    {
        var db = CreateContext(connectionString);
        db.CurrentProjectId = projectId;
        return db;
    }

    public async Task<int> AddProjectAsync(string slug, bool isActive = true)
    {
        await using var db = CreateContext(connectionString);
        var project = new Project { Name = slug, Slug = slug, IsActive = isActive, CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project.Id;
    }

    private static readonly ServiceProvider IdentityServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    internal static DocProDbContext CreateContext(string connectionString, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<DocProDbContext>()
            .UseNpgsql(connectionString)
            .UseApplicationServiceProvider(IdentityServices)
            .AddInterceptors(interceptors)
            .Options);

    internal async Task ResetAsync()
    {
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await respawner.ResetAsync(connection);
        }

        ProjectId = await AddProjectAsync("default");
    }

    public IDbContextFactory<DocProDbContext> ForProject(int projectId) => new PinnedFactory(this, projectId);

    private sealed class PinnedFactory(TestDatabase database, int projectId) : IDbContextFactory<DocProDbContext>
    {
        public DocProDbContext CreateDbContext() => database.CreateDbContext(projectId);
    }
}
