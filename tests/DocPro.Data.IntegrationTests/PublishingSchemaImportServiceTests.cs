using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// The schema import end to end (PLAN.md §6.5, D12): load the local state, plan, and write it in
/// one transaction. The matching rules themselves are covered by <c>SchemaImporterTests</c>
/// without a database; these cover what only a database can show — the two saves binding
/// generated ids, a preview writing nothing, and a re-import reading back what the last one wrote.
/// </summary>
public sealed class PublishingSchemaImportServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 9, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly PublishingSchema Schema = new(
        [new PublishingItemSetOption("301", "Αποφάσεις Δημάρχου"), new PublishingItemSetOption("302", "Διακηρύξεις")],
        [new PublishingVocabularyOption("7", "Γλώσσες", ["Ελληνικά", "Αγγλικά"])],
        [
            new PublishingTemplateOption("5", "Απόφαση",
            [
                new PublishingPropertyOption("dcterms:title", "1", "Τίτλος") { IsRequired = true },
                new PublishingPropertyOption("dcterms:description", "4", "Περίληψη"),
                new PublishingPropertyOption("dcterms:language", "12", "Γλώσσα") { IsRequired = true, DataTypes = ["customvocab:7"] },
            ]),
        ]);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly IPublishingTargetResolver _resolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IPublishingTarget _target = Substitute.For<IPublishingTarget>();
    private readonly IProjectSettingsService _settings = Substitute.For<IProjectSettingsService>();
    private TestDatabase _database = null!;
    private PublishingSchemaImportService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(PublishingSchemaImportServiceTests));
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_target);
        _target.ReadSchemaAsync(Arg.Any<CancellationToken>()).Returns(PublishingSchemaReadResult.Succeeded(Schema));
        _service = new PublishingSchemaImportService(_database, _resolver, _settings, _clock);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Without_a_target_every_step_fails_with_a_reason()
    {
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((IPublishingTarget?)null);

        var load = await _service.LoadAsync(Ct);
        var apply = await _service.ApplyAsync(Everything(), Ct);

        Assert.False(load.Success);
        Assert.Null(load.Catalog);
        Assert.False(apply.Success);
        Assert.Equal(load.ErrorMessage, apply.ErrorMessage);
    }

    /// <summary>An import retires whatever the target no longer lists, so a partial read must write nothing.</summary>
    [Fact]
    public async Task A_failed_read_writes_nothing_and_records_no_import()
    {
        _target.ReadSchemaAsync(Arg.Any<CancellationToken>()).Returns(PublishingSchemaReadResult.Failed("HTTP 502"));

        var report = await _service.ApplyAsync(Everything(), Ct);

        Assert.False(report.Success);
        Assert.Equal("HTTP 502", report.ErrorMessage);
        await using var db = _database.CreateDbContext();
        Assert.Empty(await db.Categories.ToListAsync(Ct));
        await _settings.DidNotReceiveWithAnyArgs().SetAsync(default!, default!, default!, default, Ct);
    }

    [Fact]
    public async Task Load_offers_everything_as_new_on_a_fresh_instance()
    {
        var result = await _service.LoadAsync(Ct);

        Assert.True(result.Success);
        var catalog = result.Catalog!;
        Assert.All(catalog.ItemSets, s => Assert.Equal(SchemaImportChoiceState.New, s.State));
        Assert.Equal(SchemaImportChoiceState.New, Assert.Single(catalog.Vocabularies).State);
        var template = Assert.Single(catalog.Templates);
        Assert.Equal(SchemaImportChoiceState.New, template.State);
        Assert.DoesNotContain(template.Fields, f => string.Equals(f.Term, "dcterms:title", StringComparison.Ordinal));
    }

    /// <summary>A preview is the apply with the save left out — same report, no rows, no import recorded.</summary>
    [Fact]
    public async Task Preview_reports_the_same_changes_as_apply_without_writing_anything()
    {
        var preview = await _service.PreviewAsync(Everything(), Ct);

        await using (var db = _database.CreateDbContext())
        {
            Assert.Empty(await db.Categories.ToListAsync(Ct));
            Assert.Empty(await db.FormTemplates.ToListAsync(Ct));
        }

        await _settings.DidNotReceiveWithAnyArgs().SetAsync(default!, default!, default!, default, Ct);

        var apply = await _service.ApplyAsync(Everything(), Ct);

        Assert.True(preview.Success);
        Assert.Equal(["Αποφάσεις Δημάρχου", "Διακηρύξεις"], preview.Categories.Added);
        Assert.Equal(preview.Categories.Added, apply.Categories.Added);
        Assert.Equal(preview.TemplateVersionsCreated, apply.TemplateVersionsCreated);
        Assert.Equal(preview.FieldsImported, apply.FieldsImported);
        Assert.Equal(preview.MappingsWritten, apply.MappingsWritten);
    }

    /// <summary>The second save is what binds the form to its document type and the select field to its vocabulary.</summary>
    [Fact]
    public async Task Apply_writes_the_schema_with_generated_ids_bound_and_records_the_import()
    {
        var report = await _service.ApplyAsync(Everything(), Ct);

        Assert.True(report.Success);
        Assert.Equal(["Απόφαση"], report.TemplateVersionsCreated);
        Assert.Equal(2, report.FieldsImported);

        await using var db = _database.CreateDbContext();
        Assert.Equal(["301", "302"], (await db.Categories.OrderBy(c => c.ExternalItemSetId).ToListAsync(Ct)).Select(c => c.ExternalItemSetId), StringComparer.Ordinal);

        var vocabulary = await db.Vocabularies.Include(v => v.Terms).SingleAsync(Ct);
        Assert.Equal("7", vocabulary.ExternalId);
        Assert.Equal(["Ελληνικά", "Αγγλικά"], vocabulary.Terms.OrderBy(t => t.SortOrder).Select(t => t.ValueEl), StringComparer.Ordinal);

        var type = await db.DocumentTypes.SingleAsync(Ct);
        Assert.Equal("5", type.ExternalTemplateId);

        var form = await db.FormTemplates.Include(t => t.Fields).SingleAsync(Ct);
        Assert.Equal(type.Id, form.DocumentTypeId);
        Assert.Equal(FormTemplateState.Published, form.State);
        Assert.Equal("5", form.SourceTemplateExternalId);
        var language = Assert.Single(form.Fields, f => f.FieldType == FieldType.SingleSelect);
        Assert.Equal(vocabulary.Id, language.VocabularyId);
        Assert.True(language.IsRequired);

        var mappings = await db.PublishingMappings.ToListAsync(Ct);
        Assert.Equal(report.MappingsWritten, mappings.Count);
        Assert.Contains(mappings, m => string.Equals(m.SourceKey, language.Key, StringComparison.Ordinal) && string.Equals(m.CustomVocabId, "7", StringComparison.Ordinal));

        await _settings.Received(1).SetAsync("Omeka", "SchemaImportedAt", Start.ToString("O", System.Globalization.CultureInfo.InvariantCulture), false, Ct);
    }

    /// <summary>"Ανανέωση σχήματος" with nothing new on the target is a no-op — no new form version.</summary>
    [Fact]
    public async Task Re_applying_an_unchanged_schema_changes_nothing()
    {
        await _service.ApplyAsync(Everything(), Ct);

        var again = await _service.ApplyAsync(Everything(), Ct);

        Assert.True(again.Success);
        Assert.False(again.HasChanges);
        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.FormTemplates.CountAsync(Ct));
        Assert.Equal(2, await db.Categories.CountAsync(Ct));
    }

    /// <summary>Earlier choices are not stored; they are read back from what the last import linked.</summary>
    [Fact]
    public async Task After_an_import_load_marks_what_was_imported_and_preselects_it()
    {
        await _service.ApplyAsync(Selection(itemSets: ["301"], vocabularies: [], templateTerms: ["dcterms:language"]), Ct);

        var catalog = (await _service.LoadAsync(Ct)).Catalog!;

        Assert.Equal(SchemaImportChoiceState.Imported, catalog.ItemSets.Single(s => string.Equals(s.ExternalId, "301", StringComparison.Ordinal)).State);
        Assert.Equal(SchemaImportChoiceState.New, catalog.ItemSets.Single(s => string.Equals(s.ExternalId, "302", StringComparison.Ordinal)).State);
        Assert.Equal(SchemaImportChoiceState.Imported, Assert.Single(catalog.Templates).State);
        Assert.Equal(["301"], catalog.DefaultSelection.ItemSetIds, StringComparer.Ordinal);
        Assert.True(catalog.DefaultSelection.TemplateTerms.ContainsKey("5"));
    }

    /// <summary>Leaving an imported item set out retires it — never deletes it, since records may point at it.</summary>
    [Fact]
    public async Task Leaving_an_imported_item_set_out_retires_it()
    {
        await _service.ApplyAsync(Everything(), Ct);

        var report = await _service.ApplyAsync(Selection(itemSets: ["301"], vocabularies: ["7"], templateTerms: ["dcterms:description", "dcterms:language"]), Ct);

        Assert.Equal(["Διακηρύξεις"], report.Categories.Retired);
        await using var db = _database.CreateDbContext();
        Assert.True((await db.Categories.SingleAsync(c => c.ExternalItemSetId == "302", Ct)).IsRetired);
    }

    /// <summary>The preview tells the admin which records the publishing gate will hold back.</summary>
    [Fact]
    public async Task The_report_counts_records_pinned_to_a_local_form()
    {
        var catalogue = await Catalogue.SeedAsync(_database);
        await using (var db = _database.CreateDbContext())
        {
            var neverPushed = Document.CreateDraft("Τοπικό Α", catalogue.Classification, catalogue.LocalTemplateId);
            var alreadyPushed = Document.CreateDraft("Τοπικό Β", catalogue.Classification, catalogue.LocalTemplateId);
            alreadyPushed.RecordSyncOutcome("77", SyncState.Synced, "hash", Start);
            var imported = Document.CreateDraft("Εισαγόμενο", catalogue.Classification, catalogue.ImportedTemplateId);
            foreach (var document in new[] { neverPushed, alreadyPushed, imported })
            {
                document.RecordCreation(Start, "cataloguer");
            }

            db.Documents.AddRange(neverPushed, alreadyPushed, imported);
            await db.SaveChangesAsync(Ct);
        }

        var report = await _service.PreviewAsync(Everything(), Ct);

        Assert.Equal(2, report.LocalSchemaDocuments);
        Assert.Equal(1, report.LocalSchemaDocumentsAlreadyPublished);
    }

    private static SchemaImportSelection Everything() =>
        Selection(itemSets: ["301", "302"], vocabularies: ["7"], templateTerms: ["dcterms:description", "dcterms:language"]);

    private static SchemaImportSelection Selection(string[] itemSets, string[] vocabularies, string[] templateTerms) => new(
        itemSets.ToHashSet(StringComparer.Ordinal),
        vocabularies.ToHashSet(StringComparer.Ordinal),
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { ["5"] = templateTerms.ToHashSet(StringComparer.Ordinal) });
}
