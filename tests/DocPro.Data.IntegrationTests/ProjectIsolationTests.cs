using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// Spec §4.2 against a real SQL Server: the filter hides other projects, a missing project hides
/// everything and refuses writes, and the composite foreign keys make the database itself refuse
/// a record that borrows another project's lookups.
/// </summary>
public sealed class ProjectIsolationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private int _projectA;
    private int _projectB;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ProjectIsolationTests));
        _projectA = _database.ProjectId;
        _projectB = await _database.AddProjectAsync("other");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Rows_of_one_project_are_invisible_from_another()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var other = _database.CreateDbContext(_projectB);

        Assert.Empty(await other.Categories.ToListAsync(Ct));
    }

    [Fact]
    public async Task Without_a_current_project_nothing_is_visible()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var none = _database.CreateDbContext(null);

        Assert.Empty(await none.Categories.ToListAsync(Ct));
    }

    [Fact]
    public async Task Saving_without_a_current_project_throws()
    {
        await using var none = _database.CreateDbContext(null);
        none.Categories.Add(new Category { Name = "Πολεοδομία" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task A_row_loaded_in_one_project_cannot_be_saved_from_another()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");
        await using var db = _database.CreateDbContext(_projectA);
        var category = await db.Categories.SingleAsync(Ct);

        db.CurrentProjectId = _projectB;
        category.Name = "Μετονομασία";

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Children_added_through_a_navigation_take_the_parents_project()
    {
        await using (var db = _database.CreateDbContext(_projectA))
        {
            var category = new Category { Name = "Δημοτικό Συμβούλιο" };
            category.SubCategories.Add(new SubCategory { Name = "Αποφάσεις" });
            db.Categories.Add(category);
            await db.SaveChangesAsync(Ct);
        }

        await using var read = _database.CreateDbContext(_projectA);
        var projectIds = await read.SubCategories.Select(s => EF.Property<int>(s, ProjectScoping.PropertyName)).ToListAsync(Ct);

        Assert.Equal([_projectA], projectIds);
    }

    [Fact]
    public async Task The_database_refuses_a_record_filed_under_another_projects_category()
    {
        var foreignCategoryId = await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var db = _database.CreateDbContext(_projectB);
        var (documentTypeId, templateId) = await AddTypeAndTemplateAsync(db);

        var document = Document.CreateDraft("Πρακτικό 1", new DocumentClassification(foreignCategoryId, null, documentTypeId), templateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        db.Documents.Add(document);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Bypassing_soft_delete_keeps_the_project_filter()
    {
        var categoryId = await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");
        await using (var db = _database.CreateDbContext(_projectA))
        {
            var (documentTypeId, templateId) = await AddTypeAndTemplateAsync(db);
            var document = Document.CreateDraft("Πρακτικό 1", new DocumentClassification(categoryId, null, documentTypeId), templateId);
            document.RecordCreation(DateTimeOffset.UtcNow, "test");
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }

        await using var other = _database.CreateDbContext(_projectB);

        Assert.Equal(0, await other.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).CountAsync(Ct));
    }

    private async Task<int> AddCategoryAsync(int projectId, string name)
    {
        await using var db = _database.CreateDbContext(projectId);
        var category = new Category { Name = name };
        db.Categories.Add(category);
        await db.SaveChangesAsync(Ct);
        return category.Id;
    }

    private static async Task<(int DocumentTypeId, int TemplateId)> AddTypeAndTemplateAsync(DocProDbContext db)
    {
        var documentType = new DocumentType { Name = "Πρακτικό" };
        var template = new FormTemplate { Name = "Πρακτικό", Version = 1, State = FormTemplateState.Published };
        db.AddRange(documentType, template);
        await db.SaveChangesAsync(Ct);
        return (documentType.Id, template.Id);
    }
}
