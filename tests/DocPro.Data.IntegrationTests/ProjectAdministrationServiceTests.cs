using DocPro.Data.Cataloguing;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §6.1/§6.2: creating and managing projects, and the counts the picker and the projects page show.</summary>
public sealed class ProjectAdministrationServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 6, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private TestDatabase _database = null!;
    private ProjectAdministrationService _service = null!;
    private ProjectStatisticsService _statistics = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ProjectAdministrationServiceTests));
        _service = new ProjectAdministrationService(_database, _clock);
        _statistics = new ProjectStatisticsService(_database);

        await using var db = _database.CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "u1", UserName = "u1@example.org" },
            new ApplicationUser { Id = "u2", UserName = "u2@example.org" },
            new ApplicationUser { Id = "u3", UserName = "u3@example.org" },
            new ApplicationUser { Id = "u4", UserName = "u4@example.org" });
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Creating_a_project_trims_the_name_and_records_who_created_it()
    {
        var result = await _service.CreateAsync("  Αρχείο Τύπου  ", null, "archeio-typou", "admin@example.org", Ct);

        Assert.True(result.Succeeded);
        await using var db = _database.CreateDbContext();
        var project = await db.Projects.SingleAsync(p => p.Id == result.ProjectId, Ct);
        Assert.Equal(("Αρχείο Τύπου", "archeio-typou", true, "admin@example.org", Now), (project.Name, project.Slug, project.IsActive, project.CreatedBy, project.CreatedAt));
    }

    [Theory]
    [InlineData("", "valid-slug", ProjectAdministrationError.NameRequired)]
    [InlineData("Όνομα", "Not Valid", ProjectAdministrationError.SlugInvalid)]
    [InlineData("Όνομα", "default", ProjectAdministrationError.SlugTaken)]
    public async Task Creating_a_project_refuses_bad_input(string name, string slug, ProjectAdministrationError expected)
    {
        var result = await _service.CreateAsync(name, null, slug, null, Ct);

        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public async Task Renaming_keeps_the_slug()
    {
        var result = await _service.RenameAsync(_database.ProjectId, "Νέο όνομα", null, Ct);

        Assert.True(result.Succeeded);
        var overview = (await _service.ListAsync(Ct)).Single();
        Assert.Equal(("Νέο όνομα", "default"), (overview.Name, overview.Slug));
    }

    [Fact]
    public async Task Renaming_or_deactivating_a_missing_project_reports_not_found()
    {
        Assert.Equal(ProjectAdministrationError.NotFound, (await _service.RenameAsync(9999, "x", null, Ct)).Error);
        Assert.Equal(ProjectAdministrationError.NotFound, (await _service.SetActiveAsync(9999, false, Ct)).Error);
    }

    [Fact]
    public async Task A_project_can_be_deactivated_and_reactivated()
    {
        await _service.SetActiveAsync(_database.ProjectId, false, Ct);
        Assert.False((await _service.ListAsync(Ct)).Single().IsActive);

        await _service.SetActiveAsync(_database.ProjectId, true, Ct);
        Assert.True((await _service.ListAsync(Ct)).Single().IsActive);
    }

    [Fact]
    public async Task Members_are_replaced_from_the_project_side()
    {
        await _service.SetMembersAsync(_database.ProjectId, ["u1", "u2"], Ct);
        await _service.SetMembersAsync(_database.ProjectId, ["u2"], Ct);

        Assert.Equal(["u2"], await _service.GetMemberIdsAsync(_database.ProjectId, Ct));
    }

    [Fact]
    public async Task Projects_are_replaced_from_the_user_side()
    {
        var other = await _database.AddProjectAsync("other");

        await _service.SetProjectsOfUserAsync("u1", [_database.ProjectId, other], Ct);
        await _service.SetProjectsOfUserAsync("u1", [other], Ct);

        Assert.Equal([other], await _service.GetProjectIdsOfUserAsync("u1", Ct));
        Assert.Equal(["u1"], await _service.GetMemberIdsAsync(other, Ct));
        Assert.Equal([other], (await _service.GetMembershipsByUserAsync(Ct))["u1"]);
    }

    [Fact]
    public async Task The_overview_counts_each_projects_own_documents_members_and_settings()
    {
        var other = await _database.AddProjectAsync("other");
        var catalogue = await Catalogue.SeedAsync(_database);
        await AddDocumentAsync(_database.ProjectId, catalogue);
        await using (var db = _database.CreateDbContext())
        {
            db.ProjectSettings.AddRange(
                new ProjectSetting { Section = "Storage", Key = "Provider", Value = "LocalDisk" },
                new ProjectSetting { Section = "Omeka", Key = "Enabled", Value = "true" },
                new ProjectSetting { Section = "Omeka", Key = "SchemaImportedAt", Value = "2026-10-01T00:00:00Z" });
            db.ProjectMembers.Add(new ProjectMember { ProjectId = _database.ProjectId, UserId = "u1" });
            await db.SaveChangesAsync(Ct);
        }

        var overview = (await _service.ListAsync(Ct)).ToDictionary(o => o.Id);

        Assert.Equal((1, 1, true, true, true), (overview[_database.ProjectId].DocumentCount, overview[_database.ProjectId].MemberCount,
            overview[_database.ProjectId].StorageConfigured, overview[_database.ProjectId].PublishingEnabled, overview[_database.ProjectId].SchemaImported));
        Assert.Equal((0, 0, false, false, false), (overview[other].DocumentCount, overview[other].MemberCount,
            overview[other].StorageConfigured, overview[other].PublishingEnabled, overview[other].SchemaImported));
    }

    [Fact]
    public async Task Deleting_a_project_removes_all_its_data_and_leaves_other_projects_alone()
    {
        var doomedId = _database.ProjectId;
        var otherId = await _database.AddProjectAsync("other");

        var doomedCatalogue = await Catalogue.SeedAsync(_database, doomedId);
        var otherCatalogue = await Catalogue.SeedAsync(_database, otherId);
        await SeedEverythingScopedAsync(doomedId, doomedCatalogue, memberUserId: "u1", lastProjectUserId: "u2");
        await SeedEverythingScopedAsync(otherId, otherCatalogue, memberUserId: "u3", lastProjectUserId: "u4");

        // Both projects carry the same one-row-per-table seed, so a before/after comparison that
        // happened to be comparing two all-zero arrays would prove nothing about isolation.
        var otherCountsBefore = await CollectScopedCountsAsync(otherId);
        Assert.All(otherCountsBefore, count => Assert.True(count > 0, "the 'other' project's own seed should not be empty"));

        var result = await _service.DeleteAsync(doomedId, Ct);

        Assert.True(result.Succeeded);

        await using (var unscoped = _database.CreateDbContext(null))
        {
            Assert.False(await unscoped.Projects.AnyAsync(p => p.Id == doomedId, Ct));
            Assert.Empty(await unscoped.ProjectMembers.Where(m => m.ProjectId == doomedId).ToListAsync(Ct));
            Assert.Null(await unscoped.Users.Where(u => u.Id == "u2").Select(u => u.LastProjectId).SingleAsync(Ct));

            Assert.Equal(["u3"], await unscoped.ProjectMembers.Where(m => m.ProjectId == otherId).Select(m => m.UserId).ToListAsync(Ct));
            Assert.Equal(otherId, await unscoped.Users.Where(u => u.Id == "u4").Select(u => u.LastProjectId).SingleAsync(Ct));
        }

        var doomedCountsAfter = await CollectScopedCountsAsync(doomedId);
        Assert.All(doomedCountsAfter, count => Assert.Equal(0, count));

        var otherCountsAfter = await CollectScopedCountsAsync(otherId);
        Assert.Equal(otherCountsBefore, otherCountsAfter);
    }

    [Fact]
    public async Task Deleting_a_missing_project_reports_not_found()
    {
        Assert.Equal(ProjectAdministrationError.NotFound, (await _service.DeleteAsync(9999, Ct)).Error);
    }

    /// <summary>One row in every project-scoped table <see cref="ProjectAdministrationService.DeleteAsync"/>
    /// touches, plus a membership and a user whose <c>LastProjectId</c> points here — everything the
    /// delete test needs gone afterwards. <paramref name="memberUserId"/> and
    /// <paramref name="lastProjectUserId"/> are per call, so seeding two projects with this never
    /// collides on the same user.</summary>
    private async Task SeedEverythingScopedAsync(int projectId, Catalogue catalogue, string memberUserId, string lastProjectUserId)
    {
        await using var db = _database.CreateDbContext(projectId);

        var document = Document.CreateDraft("Πρακτικό", catalogue.Classification, catalogue.ImportedTemplateId);
        document.RecordCreation(_clock.GetUtcNow(), "test");
        db.Documents.Add(document);

        var deletedDocument = Document.CreateDraft("Διαγραμμένο", catalogue.Classification, catalogue.ImportedTemplateId);
        deletedDocument.RecordCreation(_clock.GetUtcNow(), "test");
        deletedDocument.SoftDelete(_clock.GetUtcNow());
        db.Documents.Add(deletedDocument);

        var vocabulary = new Vocabulary { Name = "Λεξιλόγιο" };
        vocabulary.Terms.Add(new VocabularyTerm { Code = "oros", ValueEl = "Όρος" });
        db.Vocabularies.Add(vocabulary);

        db.PublishingMappings.Add(new PublishingMapping { SourceKey = "title", TargetTerm = "dcterms:title", TargetPropertyId = "1" });
        db.ReconciliationRuns.Add(new ReconciliationRun { StartedAt = _clock.GetUtcNow() });
        db.ProjectSettings.Add(new ProjectSetting { Section = "Storage", Key = "Provider", Value = "LocalDisk" });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = memberUserId });

        await db.SaveChangesAsync(Ct);

        // On the imported template and pointed at the vocabulary saved just above, so the delete
        // exercises both FieldDefinitions' composite FK to FormTemplates and its Restrict FK to
        // Vocabularies — and the order DeleteAsync deletes them in (FieldDefinitions before either).
        db.FieldDefinitions.Add(new FieldDefinition
        {
            TemplateId = catalogue.ImportedTemplateId,
            Key = "topic",
            LabelEl = "Θέμα",
            FieldType = FieldType.SingleSelect,
            VocabularyId = vocabulary.Id,
        });

        db.DocumentFiles.Add(new DocumentFile
        {
            DocumentId = document.Id,
            StorageProvider = "LocalDisk",
            RelativePath = "2026/file.pdf",
            FileName = "file.pdf",
            MimeType = "application/pdf",
        });

        var user = await db.Users.SingleAsync(u => u.Id == lastProjectUserId, Ct);
        user.LastProjectId = projectId;

        await db.SaveChangesAsync(Ct);
    }

    /// <summary>One count per project-scoped table, in no particular order — enough to prove a
    /// delete swept everything in one project and touched nothing in another.</summary>
    private async Task<int[]> CollectScopedCountsAsync(int projectId)
    {
        await using var db = _database.CreateDbContext(projectId);
        return
        [
            await db.Categories.CountAsync(Ct),
            await db.SubCategories.CountAsync(Ct),
            await db.DocumentTypes.CountAsync(Ct),
            await db.FormTemplates.CountAsync(Ct),
            await db.FieldDefinitions.CountAsync(Ct),
            await db.Vocabularies.CountAsync(Ct),
            await db.VocabularyTerms.CountAsync(Ct),
            await db.PublishingMappings.CountAsync(Ct),
            await db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).CountAsync(Ct),
            await db.DocumentFiles.CountAsync(Ct),
            await db.ReconciliationRuns.CountAsync(Ct),
            await db.ProjectSettings.CountAsync(Ct),
        ];
    }

    [Fact]
    public async Task Statistics_cover_every_requested_project_with_zeros_when_empty()
    {
        var other = await _database.AddProjectAsync("other");
        var catalogue = await Catalogue.SeedAsync(_database);
        var documentId = await AddDocumentAsync(_database.ProjectId, catalogue);
        await using (var db = _database.CreateDbContext())
        {
            var doc = await db.Documents.SingleAsync(d => d.Id == documentId, Ct);
            doc.MarkSyncFailed("HTTP 500");
            await db.SaveChangesAsync(Ct);
        }

        var statistics = await _statistics.GetAsync([_database.ProjectId, other], Ct);

        Assert.Equal(new ProjectStatistics(1, 1, 1), statistics[_database.ProjectId]);
        Assert.Equal(new ProjectStatistics(0, 0, 0), statistics[other]);
    }

    private async Task<int> AddDocumentAsync(int projectId, Catalogue catalogue)
    {
        var document = Document.CreateDraft("Πρακτικό", catalogue.Classification, catalogue.ImportedTemplateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        await using var db = _database.CreateDbContext(projectId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Id;
    }
}
