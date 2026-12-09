using System.Text.RegularExpressions;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Tests;

/// <summary>
/// The structural guarantees behind project isolation (spec §3.3–§4.2). Each of these is a mistake
/// that compiles, passes every feature test written for the happy path, and leaks one project's
/// records into another — so the model itself is what gets checked.
/// </summary>
public sealed partial class ProjectModelTests
{
    private static readonly ServiceProvider IdentityServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    private static readonly HashSet<Type> ExpectedScoped =
    [
        typeof(Category), typeof(SubCategory), typeof(DocumentType), typeof(Document), typeof(DocumentFile),
        typeof(ReconciliationRun), typeof(FormTemplate), typeof(FieldDefinition),
        typeof(Vocabulary), typeof(VocabularyTerm), typeof(PublishingMapping), typeof(ProjectSetting),
    ];

    private static DocProDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<DocProDbContext>()
            .UseNpgsql("Host=unused;Database=unused")
            .UseApplicationServiceProvider(IdentityServices)
            .Options);

    [Fact]
    public void Exactly_the_project_data_is_project_scoped()
    {
        using var db = CreateContext();

        var scoped = db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()).Select(t => t.ClrType).ToHashSet();

        Assert.Equal(ExpectedScoped, scoped);
    }

    [Fact]
    public void Every_scoped_entity_has_the_project_filter()
    {
        using var db = CreateContext();

        foreach (var entityType in db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            Assert.Contains(entityType.GetDeclaredQueryFilters(), f => string.Equals(f.Key, ProjectScoping.FilterName, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Only_project_members_carry_a_project_id_without_being_scoped()
    {
        using var db = CreateContext();

        var unscopedWithProjectId = db.Model.GetEntityTypes()
            .Where(t => !t.IsProjectScoped() && t.FindProperty(ProjectScoping.PropertyName) is not null)
            .Select(t => t.ClrType)
            .ToList();

        Assert.Equal([typeof(ProjectMember)], unscopedWithProjectId);
    }

    [Fact]
    public void References_between_scoped_entities_include_the_project_on_both_sides()
    {
        using var db = CreateContext();

        foreach (var entityType in db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            foreach (var foreignKey in entityType.GetForeignKeys().Where(fk => fk.PrincipalEntityType.IsProjectScoped()))
            {
                Assert.Contains(foreignKey.Properties, p => string.Equals(p.Name, ProjectScoping.PropertyName, StringComparison.Ordinal));
                Assert.Contains(foreignKey.PrincipalKey.Properties, p => string.Equals(p.Name, ProjectScoping.PropertyName, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void Soft_delete_is_a_named_filter_so_it_can_be_bypassed_alone()
    {
        using var db = CreateContext();

        var filters = db.Model.FindEntityType(typeof(Document))!.GetDeclaredQueryFilters();

        Assert.Contains(filters, f => string.Equals(f.Key, ProjectScoping.SoftDeleteFilterName, StringComparison.Ordinal));
        Assert.DoesNotContain(filters, f => f.IsAnonymous);
    }

    [Fact]
    public void No_source_file_bypasses_every_filter_at_once()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => BareIgnoreQueryFilters().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DocPro.Linux.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("DocPro.Linux.slnx not found above the test output.");
    }

    [GeneratedRegex(@"IgnoreQueryFilters\(\s*\)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BareIgnoreQueryFilters();

    [Fact]
    public void The_migrations_match_the_model()
    {
        using var db = CreateContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
