using System.Linq.Expressions;
using DocPro.Data.Cataloguing;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using DocPro.Data.Settings;
using DocPro.DynamicForms;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data;

/// <summary>
/// The application's single DbContext: Identity plus the cataloguing data.
/// One deployment per client holding several projects: every project-scoped
/// table is filtered to <see cref="CurrentProjectId"/> and stamped with it on insert.
/// Also the Data Protection key store, so encrypted settings survive redeploys without extra
/// infrastructure.
/// </summary>
public class DocProDbContext(DbContextOptions<DocProDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IDataProtectionKeyContext
{
    /// <summary>
    /// The project every scoped query is limited to and every scoped insert is stamped with. Null
    /// fails closed: scoped queries return nothing and scoped saves throw. Set by
    /// <c>ProjectScopedDbContextFactory</c> from the scope's <c>IProjectContext</c>.
    /// </summary>
    public int? CurrentProjectId { get; set; }

    public DbSet<InstanceSetting> InstanceSettings => Set<InstanceSetting>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<ProjectSetting> ProjectSettings => Set<ProjectSetting>();

    public DbSet<FormTemplate> FormTemplates => Set<FormTemplate>();

    public DbSet<FieldDefinition> FieldDefinitions => Set<FieldDefinition>();

    public DbSet<Vocabulary> Vocabularies => Set<Vocabulary>();

    public DbSet<VocabularyTerm> VocabularyTerms => Set<VocabularyTerm>();

    public DbSet<PublishingMapping> PublishingMappings => Set<PublishingMapping>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<SubCategory> SubCategories => Set<SubCategory>();

    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentFile> DocumentFiles => Set<DocumentFile>();

    public DbSet<ReconciliationRun> ReconciliationRuns => Set<ReconciliationRun>();

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Entity configurations live in separate IEntityTypeConfiguration<T> classes
        // under Configurations/ and are discovered automatically from here.
        builder.ApplyConfigurationsFromAssembly(typeof(DocProDbContext).Assembly);

        ApplyProjectFilters(builder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampProjectIds();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampProjectIds();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// <c>e =&gt; EF.Property&lt;int&gt;(e, "ProjectId") == this.CurrentProjectId</c> on every scoped
    /// entity, built by hand because the entity types are only known at runtime. Referencing the
    /// context instance is what makes EF read <see cref="CurrentProjectId"/> per query rather than
    /// baking one value into the cached model.
    /// </summary>
    private void ApplyProjectFilters(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            var entity = Expression.Parameter(entityType.ClrType, "e");
            var projectId = Expression.Call(
                typeof(EF), nameof(EF.Property), [typeof(int)], entity, Expression.Constant(ProjectScoping.PropertyName));
            var current = Expression.Property(Expression.Constant(this), nameof(CurrentProjectId));
            var body = Expression.Equal(Expression.Convert(projectId, typeof(int?)), current);

            entityType.SetQueryFilter(ProjectScoping.FilterName, Expression.Lambda(body, entity));
        }
    }

    /// <summary>
    /// New scoped rows take the current project; anything already carrying another project's id
    /// is refused.
    /// </summary>
    private void StampProjectIds()
    {
        ChangeTracker.DetectChanges();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached || !entry.Metadata.IsProjectScoped())
            {
                continue;
            }

            var current = CurrentProjectId ?? throw new InvalidOperationException(
                $"Cannot save {entry.Metadata.DisplayName()} without a current project. Set IProjectContext before touching project data.");

            var property = entry.Property(ProjectScoping.PropertyName);
            var value = (int)property.CurrentValue!;

            if (entry.State == EntityState.Added && (property.IsTemporary || value == 0))
            {
                property.CurrentValue = current;
            }
            else if (value != current)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.DisplayName()} belongs to project {value}, not the current project {current}.");
            }
        }
    }
}
