using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Projects;

/// <summary>
/// How a table becomes part of one project <c>ProjectId</c> is a shadow property:
/// five of the scoped entities live in <c>DocPro.DynamicForms</c>, which may not reference this
/// assembly, so there is no base class or interface they could share.
/// </summary>
public static class ProjectScoping
{
    public const string PropertyName = "ProjectId";

    /// <summary>The named query filter that limits every scoped query to <c>DocProDbContext.CurrentProjectId</c>.</summary>
    public const string FilterName = "Project";

    /// <summary>
    /// <c>Document</c>'s soft-delete filter. Named so it can be bypassed on its own: calling
    /// <c>IgnoreQueryFilters</c> with no arguments would drop the project filter with it.
    /// </summary>
    public const string SoftDeleteFilterName = "SoftDelete";

    private const string AnnotationName = "DocPro:ProjectScoped";

    /// <summary>
    /// Adds the shadow <c>ProjectId</c>, its foreign key to <see cref="Project"/> and the marker the
    /// filter convention and stamping in <see cref="DocProDbContext"/> look for. Restrict, not
    /// cascade: a cascade here would give SQL Server multiple cascade paths into every child table.
    /// <see cref="ProjectAdministrationService.DeleteAsync"/> deletes a project's rows itself, in
    /// FK-safe order, rather than relying on the database to cascade.
    /// </summary>
    public static EntityTypeBuilder<TEntity> IsProjectScoped<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        builder.Property<int>(PropertyName);
        builder.HasOne<Project>().WithMany().HasForeignKey(PropertyName).OnDelete(DeleteBehavior.Restrict);
        builder.HasAnnotation(AnnotationName, true);
        return builder;
    }

    public static bool IsProjectScoped(this IReadOnlyEntityType entityType) =>
        entityType.FindAnnotation(AnnotationName)?.Value is true;

    /// <summary>
    /// Pre-creates <typeparamref name="TPrincipal"/>'s shadow <c>ProjectId</c> if its own
    /// configuration hasn't added it yet. <c>ApplyConfigurationsFromAssembly</c> (used by
    /// <see cref="DocProDbContext"/>) applies <c>IEntityTypeConfiguration&lt;T&gt;</c> classes in
    /// type-name order, so a dependent whose class name sorts before its principal's — e.g.
    /// <c>DocumentConfiguration</c> before <c>DocumentTypeConfiguration</c> — would otherwise ask
    /// EF to resolve a composite principal key property it cannot yet infer a type for.
    /// </summary>
    public static void EnsureProjectIdShadowProperty<TPrincipal>(this EntityTypeBuilder builder)
        where TPrincipal : class
    {
        var principal = builder.Metadata.Model.FindEntityType(typeof(TPrincipal))!;
        if (principal.FindProperty(PropertyName) is null)
        {
            principal.AddProperty(PropertyName, typeof(int));
        }
    }
}
