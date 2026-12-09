using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data;

/// <summary>
/// Enables <c>dotnet ef</c> migrations directly against <c>DocPro.Data</c> without booting the web app,
/// matching the <see cref="IdentitySchemaVersions.Version3"/> schema used at runtime in <c>Program.cs</c>.
/// </summary>
internal sealed class DesignTimeDocProDbContextFactory : IDesignTimeDbContextFactory<DocProDbContext>
{
    private static readonly ServiceProvider IdentityServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    public DocProDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<DocProDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=docpro;Username=postgres;Password=postgres")
            .UseApplicationServiceProvider(IdentityServices);
        return new DocProDbContext(optionsBuilder.Options);
    }
}
