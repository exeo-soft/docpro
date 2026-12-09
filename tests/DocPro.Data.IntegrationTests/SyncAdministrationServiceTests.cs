using DocPro.Data.Cataloguing;
using DocPro.Data.Metadata;
using DocPro.Data.Publishing;
using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

public sealed class SyncAdministrationServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 9, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly IPublishingTargetResolver _resolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IDocumentPublisher _publisher = Substitute.For<IDocumentPublisher>();
    private TestDatabase _database = null!;
    private Catalogue _catalogue = null!;
    private SyncAdministrationService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(SyncAdministrationServiceTests));
        _catalogue = await Catalogue.SeedAsync(_database);
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IPublishingTarget>());
        _publisher.PublishAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(DocumentPublishOutcome.Succeeded("omeka-1"));
        _service = new SyncAdministrationService(_database, _resolver, _publisher);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Failed_documents_are_listed_newest_first_with_error_message()
    {
        var older = await AddRecordAsync("Πρακτικό Α", Start, d => d.MarkSyncFailed("HTTP 500"));
        var newer = await AddRecordAsync("Πρακτικό Β", Start.AddMinutes(5), d => d.MarkSyncFailed("timeout"));
        await AddRecordAsync("Πρακτικό Γ", Start.AddMinutes(10), d => d.RecordSyncOutcome("77", SyncState.Synced, "hash", Start));

        var failed = await _service.GetFailedAsync(Ct);

        Assert.Collection(
            failed,
            f =>
            {
                Assert.Equal(newer.Id, f.DocumentId);
                Assert.Equal("Πρακτικό Β", f.DocumentTitle);
                Assert.Equal("timeout", f.LastError);
            },
            f =>
            {
                Assert.Equal(older.Id, f.DocumentId);
                Assert.Equal("Πρακτικό Α", f.DocumentTitle);
            });
    }

    [Fact]
    public async Task RetryAsync_pushes_document_directly_via_publisher()
    {
        var doc = await AddRecordAsync("Πρακτικό", Start, d => d.MarkSyncFailed("HTTP 500"));

        Assert.True(await _service.RetryAsync(doc.Id, Ct));
        await _publisher.Received(1).PublishAsync(doc.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryAllAsync_pushes_every_failed_document()
    {
        var first = await AddRecordAsync("Α", Start, d => d.MarkSyncFailed("err 1"));
        var second = await AddRecordAsync("Β", Start, d => d.MarkSyncFailed("err 2"));

        Assert.Equal(2, await _service.RetryAllAsync(Ct));
        await _publisher.Received(1).PublishAsync(first.Id, Arg.Any<CancellationToken>());
        await _publisher.Received(1).PublishAsync(second.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BackfillAsync_pushes_published_unsynced_records_and_skips_drafts()
    {
        var published = await AddRecordAsync("Δημοσιευμένο", Start, d => d.Publish(Schema(), Start));
        await AddRecordAsync("Πρόχειρο", Start);

        Assert.Equal(1, await _service.BackfillAsync(Ct));
        await _publisher.Received(1).PublishAsync(published.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_without_a_target_pushes_nothing()
    {
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((IPublishingTarget?)null);
        await AddRecordAsync("Δημοσιευμένο", Start, d => d.Publish(Schema(), Start));

        Assert.Equal(0, await _service.BackfillAsync(Ct));
        await _publisher.DidNotReceive().PublishAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_media_summary_counts_files_of_records_on_the_target_only()
    {
        var onTarget = await AddRecordAsync("Synced", Start, d => d.RecordSyncOutcome("77", SyncState.Synced, "hash", Start));
        var draft = await AddRecordAsync("Draft", Start);
        await AddFilesAsync(onTarget.Id, IngestState.Ingested, IngestState.Ingested, IngestState.NotIngested, IngestState.Failed);
        await AddFilesAsync(draft.Id, IngestState.NotIngested, IngestState.NotIngested);

        var summary = await _service.GetMediaIngestSummaryAsync(Ct);

        Assert.Equal(new MediaIngestSummary(Ingested: 2, Pending: 1, Failed: 1), summary);
    }

    private async Task<Document> AddRecordAsync(string title, DateTimeOffset createdAt, Action<Document>? arrange = null)
    {
        var document = Document.CreateDraft(title, _catalogue.Classification, _catalogue.ImportedTemplateId);
        document.RecordCreation(createdAt, "cataloguer");
        arrange?.Invoke(document);

        await using var db = _database.CreateDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private async Task AddFilesAsync(int documentId, params IngestState[] states)
    {
        await using var db = _database.CreateDbContext();
        db.DocumentFiles.AddRange(states.Select((state, i) => new DocumentFile
        {
            DocumentId = documentId,
            SortOrder = i,
            StorageProvider = "Local",
            RelativePath = $"2026/{documentId}-{i}.jpg",
            FileName = $"{i}.jpg",
            MimeType = "image/jpeg",
            IngestState = state,
        }));
        await db.SaveChangesAsync(Ct);
    }

    private FormSchema Schema() =>
        new(
            _catalogue.ImportedTemplateId,
            [new BuiltInFieldSpec { Key = BasicFieldCatalog.Title, IsRequired = true, IsVisible = true, DisplayOrder = 0 }],
            []);
}
