using DocPro.Data.Cataloguing;
using DocPro.Data.Publishing;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// Direct Omeka S publishing without an outbox queue: first publish, update, payload-hash dedup,
/// media ingest, failure persistence, and local-schema gating.
/// </summary>
public sealed class DocumentPublisherTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 9, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly IPublishingTargetResolver _resolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IPublishingTarget _target = Substitute.For<IPublishingTarget>();
    private readonly IPublishingSnapshotBuilder _snapshotBuilder = Substitute.For<IPublishingSnapshotBuilder>();
    private readonly IMediaIngestSnapshotBuilder _mediaBuilder = Substitute.For<IMediaIngestSnapshotBuilder>();
    private TestDatabase _database = null!;
    private Catalogue _catalogue = null!;
    private DocumentPublisher _publisher = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(DocumentPublisherTests));
        _catalogue = await Catalogue.SeedAsync(_database);
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_target);
        _snapshotBuilder.BuildAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentPublishingSnapshot("Πρακτικό", ["301"], [], ResourceTemplateExternalId: "12"));
        _mediaBuilder.BuildAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new EmptyMediaBatch());
        _publisher = new DocumentPublisher(
            _database,
            _resolver,
            _snapshotBuilder,
            _mediaBuilder,
            _clock,
            NullLogger<DocumentPublisher>.Instance);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task First_publish_pushes_immediately_and_records_synced_state()
    {
        var document = await AddRecordAsync(_catalogue.ImportedTemplateId);
        _target.PublishAsync(Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new PublishResult(Success: true, ExternalItemId: "omeka-42", ErrorMessage: null, Warnings: []));

        var outcome = await _publisher.PublishAsync(document.Id, Ct);

        Assert.True(outcome.Success);
        Assert.Equal("omeka-42", outcome.ExternalItemId);

        await using var db = _database.CreateDbContext();
        var stored = await db.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        Assert.Equal(SyncState.Synced, stored.Sync.State);
        Assert.Equal("omeka-42", stored.Sync.ExternalItemId);
        Assert.NotNull(stored.Sync.LastSyncedPayloadHash);
        Assert.Null(stored.Sync.LastError);
    }

    [Fact]
    public async Task Re_publish_with_unchanged_payload_skips_http_update()
    {
        var document = await AddRecordAsync(_catalogue.ImportedTemplateId);
        _target.PublishAsync(Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new PublishResult(Success: true, ExternalItemId: "omeka-42", ErrorMessage: null, Warnings: []));

        await _publisher.PublishAsync(document.Id, Ct);
        var second = await _publisher.PublishAsync(document.Id, Ct);

        Assert.True(second.Success);
        await _target.Received(1).PublishAsync(Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>());
        await _target.DidNotReceive().UpdateAsync(Arg.Any<string>(), Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Failed_publish_marks_document_failed_and_persists_error()
    {
        var document = await AddRecordAsync(_catalogue.ImportedTemplateId);
        _target.PublishAsync(Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new PublishResult(Success: false, ExternalItemId: null, ErrorMessage: "HTTP 503", Warnings: []));

        var outcome = await _publisher.PublishAsync(document.Id, Ct);

        Assert.False(outcome.Success);
        Assert.Equal("HTTP 503", outcome.ErrorMessage);

        await using var db = _database.CreateDbContext();
        var stored = await db.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        Assert.Equal(SyncState.Failed, stored.Sync.State);
        Assert.Equal("HTTP 503", stored.Sync.LastError);
    }

    [Fact]
    public async Task Local_only_template_is_marked_not_publishable_and_never_sent()
    {
        var document = await AddRecordAsync(_catalogue.LocalTemplateId);

        var outcome = await _publisher.PublishAsync(document.Id, Ct);

        Assert.Equal(SyncState.NotPublishable, outcome.SyncState);
        await _target.DidNotReceive().PublishAsync(Arg.Any<DocumentPublishingSnapshot>(), Arg.Any<CancellationToken>());
    }

    private async Task<Document> AddRecordAsync(int templateVersionId)
    {
        var document = Document.CreateDraft("Πρακτικό", _catalogue.Classification, templateVersionId);
        document.RecordCreation(Start, "cataloguer");
        await using var db = _database.CreateDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private sealed class EmptyMediaBatch : IMediaIngestBatch
    {
        public IReadOnlyList<DocumentMediaSnapshot> Media => [];
        public IReadOnlyList<MediaIngestItemResult> Unresolvable => [];
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
