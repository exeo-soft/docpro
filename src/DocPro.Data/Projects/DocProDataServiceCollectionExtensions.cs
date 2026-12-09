using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DocPro.Data.Projects;

public static class DocProDataServiceCollectionExtensions
{
    /// <summary>
    /// <c>AddDbContextFactory</c> for its options plumbing, then its singleton factory swapped for
    /// <see cref="ProjectScopedDbContextFactory"/>. A factory rather than AddDbContext for the
    /// reason Program.cs has always given: a circuit-scoped DbContext is shared by every component
    /// on the page. The scoped DbContext kept here is for Identity's stores, Data Protection key
    /// persistence and the startup migration, none of which touch project data.
    /// </summary>
    public static IServiceCollection AddDocProDbContext(this IServiceCollection services, Action<DbContextOptionsBuilder> configure)
    {
        services.AddDbContextFactory<DocProDbContext>(configure);
        services.Replace(ServiceDescriptor.Scoped<IDbContextFactory<DocProDbContext>, ProjectScopedDbContextFactory>());
        services.AddScoped<IProjectContext, ProjectContext>();
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContext());
        return services;
    }
}
