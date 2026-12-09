using DocPro.Data.Cataloguing;
using DocPro.Data.Metadata;
using DocPro.Data.Publishing;
using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// DocumentService against real PostgreSQL: identity, last-write-wins save, direct Omeka S
/// publishing/unpublishing, soft-delete filtering, case-insensitive ILike search, and the
/// PostgreSQL partial unique index for active scan claims.
/// </summary>
public sealed class DocumentServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 9, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly IDocumentPublisher _publisher = Substitute.For<IDocumentPublisher>();
    private TestDatabase _database = null!;
    private Catalogue _catalogue = null!;
    private DocumentService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(DocumentServiceTests));
        _catalogue = await Catalogue.SeedAsync(_database);
        _publisher.PublishAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(DocumentPublishOutcome.NotConfigured());
        _service = new DocumentService(_database, _publisher, _clock);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task AddAsync_hands_back_the_identity_on_the_same_instance()
    {
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", _catalogue.Classification, _catalogue.ImportedTemplateId);

        await _service.AddAsync(document, "cataloguer", Ct);

        Assert.False(document.IsUnsaved);
        var stored = await _service.GetAsync(document.Id, Ct);
        Assert.NotNull(stored);
        Assert.Equal("Πρακτικό συνεδρίασης", stored.Title);
        Assert.Equal(Start, stored.CreatedAt);
        Assert.Equal("cataloguer", stored.CreatedBy);
        Assert.Equal(DocumentStatus.Draft, stored.Status);
    }

    [Fact]
    public async Task SaveAsync_uses_last_write_wins_without_row_version_conflicts()
    {
        var document = await AddDraftAsync();
        var mine = await _service.GetAsync(document.Id, Ct);
        var theirs = await _service.GetAsync(document.Id, Ct);

        theirs!.Rename("Δική τους αλλαγή");
        await _service.SaveAsync(theirs, "other", Ct);

        mine!.Rename("Δική μου αλλαγή");
        await _service.SaveAsync(mine, "cataloguer", Ct);

        Assert.Equal("Δική μου αλλαγή", (await _service.GetAsync(document.Id, Ct))!.Title);
    }

    [Fact]
    public async Task SaveAsync_of_a_synced_record_marks_it_pending_without_calling_publisher()
    {
        var document = await AddSyncedAsync();

        document.Rename("Αλλαγή 1");
        await _service.SaveAsync(document, "cataloguer", Ct);

        Assert.Equal(SyncState.Pending, document.Sync.State);
        Assert.Equal(SyncState.Pending, (await _service.GetAsync(document.Id, Ct))!.Sync.State);
        await _publisher.DidNotReceive().PublishAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublishAsync_with_publishing_disabled_publishes_locally()
    {
        var document = await AddDraftAsync();

        var outcome = await _service.PublishAsync(document, Schema(), Ct);

        Assert.False(outcome.TargetConfigured);
        Assert.True(outcome.Success);
        Assert.Equal(DocumentStatus.Published, (await _service.GetAsync(document.Id, Ct))!.Status);
        Assert.Equal(SyncState.NotSynced, document.Sync.State);
    }

    [Fact]
    public async Task PublishAsync_invokes_direct_publisher_immediately()
    {
        var document = await AddDraftAsync();
        _publisher.PublishAsync(document.Id, Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                await using var db = _database.CreateDbContext();
                var d = await db.Documents.SingleAsync(x => x.Id == document.Id, Ct);
                d.RecordSyncOutcome("omeka-99", SyncState.Synced, "hash-1", Start);
                await db.SaveChangesAsync(Ct);
                return DocumentPublishOutcome.Succeeded("omeka-99");
            });

        var outcome = await _service.PublishAsync(document, Schema(), Ct);

        Assert.True(outcome.TargetConfigured);
        Assert.True(outcome.Success);
        Assert.Equal("omeka-99", outcome.ExternalItemId);
        Assert.Equal(DocumentStatus.Published, document.Status);
        Assert.Equal(SyncState.Synced, document.Sync.State);
        Assert.Equal("omeka-99", document.Sync.ExternalItemId);
    }

    [Fact]
    public async Task PublishAsync_refuses_a_record_with_a_required_field_empty()
    {
        var document = await AddDraftAsync(title: "   ");

        await Assert.ThrowsAsync<DocumentValidationException>(() => _service.PublishAsync(document, Schema(), Ct));

        Assert.Equal(DocumentStatus.Draft, (await _service.GetAsync(document.Id, Ct))!.Status);
        await _publisher.DidNotReceive().PublishAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_hides_the_record_and_unpublishes_directly_when_requested()
    {
        var document = await AddSyncedAsync();

        await _service.DeleteAsync(document.Id, alsoFromTarget: true, Ct);

        Assert.Null(await _service.GetAsync(document.Id, Ct));
        await _publisher.Received(1).UnpublishAsync("77", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_without_the_target_leaves_what_went_out_alone()
    {
        var document = await AddSyncedAsync();

        await _service.DeleteAsync(document.Id, alsoFromTarget: false, Ct);

        await _publisher.DidNotReceive().UnpublishAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindPossibleDuplicatesAsync_matches_the_trimmed_title_ignoring_case_within_the_category()
    {
        var original = await AddDraftAsync(title: "Document 12/2026");
        var shouted = await AddDraftAsync(title: "DOCUMENT 12/2026 ");
        await AddDraftAsync(title: "Document 12/2026", categoryId: _catalogue.OtherCategoryId);
        var deleted = await AddDraftAsync(title: "Document 12/2026");
        await _service.DeleteAsync(deleted.Id, cancellationToken: Ct);

        var duplicates = await _service.FindPossibleDuplicatesAsync("  document 12/2026 ", _catalogue.CategoryId, excludeId: null, Ct);
        var excludingItself = await _service.FindPossibleDuplicatesAsync("Document 12/2026", _catalogue.CategoryId, excludeId: original.Id, Ct);

        Assert.Equal([original.Id, shouted.Id], duplicates.Select(d => d.Id).Order());
        Assert.Equal(shouted.Id, Assert.Single(excludingItself).Id);
    }

    [Fact]
    public async Task FindDocumentIdsByFilePathsAsync_names_the_record_holding_each_path()
    {
        var first = await AddDraftAsync();
        var second = await AddDraftAsync();
        var deleted = await AddDraftAsync();
        await _service.AddFileAsync(first.Id, Scan("2026/a.jpg"), Ct);
        await _service.AddFileAsync(second.Id, Scan("2026/b.jpg"), Ct);
        await _service.AddFileAsync(deleted.Id, Scan("2026/c.jpg"), Ct);
        await _service.DeleteAsync(deleted.Id, cancellationToken: Ct);

        var used = await _service.FindDocumentIdsByFilePathsAsync(["2026/a.jpg", "2026/b.jpg", "2026/c.jpg", "2026/d.jpg"], Ct);

        Assert.Equal(2, used.Count);
        Assert.Equal(first.Id, used["2026/a.jpg"]);
        Assert.Equal(second.Id, used["2026/b.jpg"]);
    }

    [Fact]
    public async Task A_scan_path_differing_only_in_case_is_refused_by_the_partial_unique_index()
    {
        var a = await AddDraftAsync();
        var b = await AddDraftAsync();
        await _service.AddFileAsync(a.Id, Scan("batch/001.jpg"), Ct);

        await Assert.ThrowsAsync<ScanAlreadyAttachedException>(() => _service.AddFileAsync(b.Id, Scan("Batch/001.JPG "), Ct));
    }

    [Fact]
    public async Task Deleting_a_record_frees_its_scans_for_another_record()
    {
        var a = await AddDraftAsync();
        var b = await AddDraftAsync();
        await _service.AddFileAsync(a.Id, Scan("batch/001.jpg"), Ct);

        await _service.DeleteAsync(a.Id, cancellationToken: Ct);
        var scans = await _service.AddFileAsync(b.Id, Scan("batch/001.jpg"), Ct);

        Assert.Single(scans);
    }

    [Fact]
    public async Task ReorderFilesAsync_renumbers_the_pages_in_the_order_given()
    {
        var document = await AddDraftAsync();
        await _service.AddFileAsync(document.Id, Scan("2026/1.jpg"), Ct);
        await _service.AddFileAsync(document.Id, Scan("2026/2.jpg"), Ct);
        var scans = await _service.AddFileAsync(document.Id, Scan("2026/3.jpg"), Ct);

        var reordered = await _service.ReorderFilesAsync(document.Id, [scans[2].Id, scans[0].Id, scans[1].Id], Ct);

        Assert.Equal(["2026/3.jpg", "2026/1.jpg", "2026/2.jpg"], reordered.Select(s => s.RelativePath), StringComparer.Ordinal);
    }

    [Fact]
    public async Task RemoveFileAsync_returns_the_pages_that_are_left()
    {
        var document = await AddDraftAsync();
        await _service.AddFileAsync(document.Id, Scan("2026/1.jpg"), Ct);
        var scans = await _service.AddFileAsync(document.Id, Scan("2026/2.jpg"), Ct);

        var left = await _service.RemoveFileAsync(document.Id, scans[0].Id, Ct);

        Assert.Equal("2026/2.jpg", Assert.Single(left).RelativePath);
        Assert.Null(await _service.FindFileAcrossProjectsAsync(scans[0].Id, Ct));
    }

    [Fact]
    public async Task SearchAsync_filters_case_insensitively_pages_newest_first_and_joins_lookup_names()
    {
        var older = await AddDraftAsync(title: "Report 1");
        await _service.AddFileAsync(older.Id, Scan("2026/1.jpg"), Ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var newer = await AddDraftAsync(title: "REPORT 2", withSubCategory: false);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await AddDraftAsync(title: "Other", categoryId: _catalogue.OtherCategoryId);
        var deleted = await AddDraftAsync(title: "Report 3");
        await _service.DeleteAsync(deleted.Id, cancellationToken: Ct);

        var criteria = new DocumentSearchCriteria(" report ", _catalogue.CategoryId, _catalogue.DocumentTypeId, DocumentStatus.Draft);
        var (firstPage, total) = await _service.SearchAsync(criteria, pageIndex: 1, pageSize: 1, Ct);
        var (secondPage, _) = await _service.SearchAsync(criteria, pageIndex: 2, pageSize: 1, Ct);

        Assert.Equal(2, total);
        var top = Assert.Single(firstPage);
        Assert.Equal(newer.Id, top.Id);
        Assert.Null(top.SubCategoryName);
        Assert.Equal("Δημοτικό Συμβούλιο", top.CategoryName);
        Assert.Equal("Πρακτικό", top.DocumentTypeName);
        var next = Assert.Single(secondPage);
        Assert.Equal(older.Id, next.Id);
        Assert.Equal("Αποφάσεις", next.SubCategoryName);
        Assert.Equal(1, next.FileCount);
    }

    [Fact]
    public async Task A_file_is_found_from_any_project_together_with_its_project()
    {
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", _catalogue.Classification, _catalogue.ImportedTemplateId);
        await _service.AddAsync(document, "cataloguer", Ct);
        var scans = await _service.AddFileAsync(document.Id, Scan("2026/1.jpg"), Ct);
        var fileId = scans[0].Id;
        var other = await _database.AddProjectAsync("other");
        var serviceInOtherProject = new DocumentService(_database.ForProject(other), _publisher, _clock);

        var found = await serviceInOtherProject.FindFileAcrossProjectsAsync(fileId, Ct);

        Assert.Equal((fileId, _database.ProjectId), (found?.File.Id, found?.ProjectId));
    }

    private async Task<Document> AddDraftAsync(string title = "Πρακτικό συνεδρίασης", int? categoryId = null, bool withSubCategory = true)
    {
        var classification = categoryId is int otherCategory
            ? new DocumentClassification(otherCategory, null, _catalogue.DocumentTypeId)
            : _catalogue.Classification with { SubCategoryId = withSubCategory ? _catalogue.SubCategoryId : null };
        var document = Document.CreateDraft(title, classification, _catalogue.ImportedTemplateId);
        await _service.AddAsync(document, "cataloguer", Ct);
        return document;
    }

    private async Task<Document> AddSyncedAsync()
    {
        var document = await AddDraftAsync();
        await using (var db = _database.CreateDbContext())
        {
            var tracked = await db.Documents.SingleAsync(d => d.Id == document.Id, Ct);
            tracked.RecordSyncOutcome("77", SyncState.Synced, "hash", Start);
            await db.SaveChangesAsync(Ct);
        }

        return (await _service.GetAsync(document.Id, Ct))!;
    }

    private FormSchema Schema() =>
        new(
            _catalogue.ImportedTemplateId,
            [new BuiltInFieldSpec { Key = BasicFieldCatalog.Title, IsRequired = true, IsVisible = true, DisplayOrder = 0 }],
            []);

    private static DocumentFile Scan(string relativePath) => new()
    {
        StorageProvider = "LocalDisk",
        RelativePath = relativePath,
        FileName = Path.GetFileName(relativePath.TrimEnd()),
        MimeType = "image/jpeg",
    };
}
