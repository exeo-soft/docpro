using DocPro.Data.Cataloguing;
using DocPro.Data.Publishing;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// Nightly reconciliation (PLAN.md §6.6): a read-only report of synced records the target no
/// longer has. The target is faked per item; the run row, the cursor and the counts are real.
/// </summary>
public sealed class ReconciliationServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 9, 21, 2, 0, 0, TimeSpan.Zero);

    private static readonly ItemExistenceResult Exists = new(ItemExistence.Exists, null);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly IPublishingTargetResolver _resolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IPublishingTarget _target = Substitute.For<IPublishingTarget>();
    private TestDatabase _database = null!;
    private Catalogue _catalogue = null!;
    private ReconciliationService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(ReconciliationServiceTests));
        _catalogue = await Catalogue.SeedAsync(_database);
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_target);
        _target.ItemExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Exists);
        _service = new ReconciliationService(_database, _resolver, _clock);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>An empty run would make the admin page look like everything had been checked.</summary>
    [Fact]
    public async Task Without_a_target_nothing_runs_and_nothing_is_recorded()
    {
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((IPublishingTarget?)null);

        Assert.Null(await _service.RunAsync("admin", Ct));
        Assert.Null(await _service.GetLatestAsync(Ct));
    }

    [Fact]
    public async Task A_clean_run_checks_only_synced_records_and_records_no_findings()
    {
        await AddSyncedAsync("Πρακτικό Α", "71");
        await AddSyncedAsync("Πρακτικό Β", "72");
        await AddRecordAsync("Πρόχειρο", arrange: null);

        var run = await _service.RunAsync(triggeredBy: null, Ct);

        Assert.NotNull(run);
        Assert.Equal(2, run.CheckedCount);
        Assert.Equal(0, run.MissingCount);
        Assert.Equal(0, run.UnknownCount);
        Assert.Null(run.Findings);
        Assert.Null(run.TriggeredBy);
        Assert.Equal(Start, run.CompletedAt);
        await _target.Received(2).ItemExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Unknown is counted apart from Missing so nobody reads an outage as a mass deletion.</summary>
    [Fact]
    public async Task Missing_and_unknown_items_are_counted_apart_and_described()
    {
        var missing = await AddSyncedAsync("Πρακτικό Α", "71");
        var unknown = await AddSyncedAsync("Πρακτικό Β", "72");
        await AddSyncedAsync("Πρακτικό Γ", "73");
        _target.ItemExistsAsync("71", Arg.Any<CancellationToken>()).Returns(new ItemExistenceResult(ItemExistence.Missing, null));
        _target.ItemExistsAsync("72", Arg.Any<CancellationToken>()).Returns(new ItemExistenceResult(ItemExistence.Unknown, "HTTP 503"));

        var run = await _service.RunAsync("admin", Ct);

        Assert.NotNull(run);
        Assert.Equal(3, run.CheckedCount);
        Assert.Equal(1, run.MissingCount);
        Assert.Equal(1, run.UnknownCount);
        Assert.Equal("admin", run.TriggeredBy);
        Assert.Contains($"#{missing.Id} «Πρακτικό Α» (Omeka 71): λείπει από τον στόχο.", run.Findings, StringComparison.Ordinal);
        Assert.Contains($"#{unknown.Id} «Πρακτικό Β» (Omeka 72): άγνωστη κατάσταση — HTTP 503", run.Findings, StringComparison.Ordinal);
    }

    /// <summary>Reconciliation reports drift and changes nothing — «καμία αυτόματη διόρθωση».</summary>
    [Fact]
    public async Task A_missing_item_leaves_the_record_untouched()
    {
        var document = await AddSyncedAsync("Πρακτικό Α", "71");
        _target.ItemExistsAsync("71", Arg.Any<CancellationToken>()).Returns(new ItemExistenceResult(ItemExistence.Missing, null));

        await _service.RunAsync(null, Ct);

        await using var db = _database.CreateDbContext();
        var record = await db.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        Assert.Equal(SyncState.Synced, record.Sync.State);
        Assert.Equal("71", record.Sync.ExternalItemId);
    }

    /// <summary>A run that reaches the end of the catalogue wraps the cursor so the next starts over.</summary>
    [Fact]
    public async Task A_run_that_reaches_the_end_wraps_the_cursor()
    {
        await AddSyncedAsync("Πρακτικό Α", "71");

        var first = await _service.RunAsync(null, Ct);
        _clock.Advance(TimeSpan.FromDays(1));
        var second = await _service.RunAsync(null, Ct);

        Assert.Equal(0, first!.LastCheckedDocumentId);
        Assert.Equal(1, second!.CheckedCount);
        Assert.Equal(second.Id, (await _service.GetLatestAsync(Ct))!.Id);
    }

    /// <summary>A full catalogue is far more than one night's HTTP calls: each run walks 500 records and leaves a cursor.</summary>
    [Fact]
    public async Task A_full_window_leaves_a_cursor_and_the_next_run_resumes_after_it()
    {
        await using (var db = _database.CreateDbContext())
        {
            for (var i = 0; i < 501; i++)
            {
                db.Documents.Add(NewRecord($"Πρακτικό {i}", d => d.RecordSyncOutcome($"{1000 + i}", SyncState.Synced, "hash", Start)));
            }

            await db.SaveChangesAsync(Ct);
        }

        var first = await _service.RunAsync(null, Ct);
        _clock.Advance(TimeSpan.FromDays(1));
        var second = await _service.RunAsync(null, Ct);

        Assert.Equal(500, first!.CheckedCount);
        Assert.NotEqual(0, first.LastCheckedDocumentId);
        Assert.Equal(1, second!.CheckedCount);
        Assert.Equal(0, second.LastCheckedDocumentId);
        await _target.Received(1).ItemExistsAsync("1500", Arg.Any<CancellationToken>());
    }

    /// <summary>A whole window drifting at once must not overflow the Findings column.</summary>
    [Fact]
    public async Task Findings_are_capped_with_a_closing_line()
    {
        _target.ItemExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ItemExistenceResult(ItemExistence.Missing, null));
        await using (var db = _database.CreateDbContext())
        {
            for (var i = 0; i < 105; i++)
            {
                db.Documents.Add(NewRecord($"Πρακτικό {i}", d => d.RecordSyncOutcome($"{1000 + i}", SyncState.Synced, "hash", Start)));
            }

            await db.SaveChangesAsync(Ct);
        }

        var run = await _service.RunAsync(null, Ct);

        Assert.Equal(105, run!.MissingCount);
        var lines = run.Findings!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(101, lines.Length);
        Assert.Equal("… και άλλα.", lines[^1]);
    }

    private Task<Document> AddSyncedAsync(string title, string externalItemId) =>
        AddRecordAsync(title, d => d.RecordSyncOutcome(externalItemId, SyncState.Synced, "hash", Start));

    private async Task<Document> AddRecordAsync(string title, Action<Document>? arrange)
    {
        var document = NewRecord(title, arrange);
        await using var db = _database.CreateDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private Document NewRecord(string title, Action<Document>? arrange)
    {
        var document = Document.CreateDraft(title, _catalogue.Classification, _catalogue.ImportedTemplateId);
        document.RecordCreation(Start, "cataloguer");
        arrange?.Invoke(document);
        return document;
    }
}
