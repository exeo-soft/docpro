# Concurrent Save Safety Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make cataloguing saves race-free so a parallel Playwright stress test can't produce duplicate records, false "changed by another user" errors, double-claimed scans, stale "Synced" states or double publishing.

**Architecture:** Five independent fixes in the data layer and the entry screen. (1) a SQL Server application lock serialises each background worker across instances; (2) the four publishing-status columns move from `Documents` to an owned 1:1 table so the worker never bumps `Documents.RowVersion`; (3) the cataloguer's save and the worker's write-back both lock the `Documents` row first, so an edit made during a push is always re-queued; (4) a filtered unique index on a path hash makes the database refuse a second active claim on a scan; (5) a per-screen gate runs the entry screen's database operations one at a time.

**Tech Stack:** .NET 10 / C# 14, EF Core 10 (SQL Server), Blazor Server + DevExpress, xUnit v3 on Microsoft.Testing.Platform, Testcontainers SQL Server, NSubstitute, FakeTimeProvider.

**Spec:** `docs/superpowers/specs/2026-10-20-concurrent-save-safety-design.md`

## Global Constraints

- Target `net10.0` / C# 14; add no NuGet packages.
- Tests: `dotnet test --project <test csproj> [--filter-class "<pattern>"] [--filter-method "<pattern>"]`. Integration tests need Docker running.
- Migrations: `dotnet ef migrations add <Name> --project src/DocPro.Data --startup-project src/DocPro.Web -- --environment Development`.
- `tests/DocPro.Data.Tests` `The_migrations_match_the_model` must stay green after every task that touches the model.
- User-facing text stays Greek and reuses existing resources (`FilesAlreadyUsedToast`, the existing "Η καταχώρηση άλλαξε από άλλον χρήστη…" message). No new user-facing strings.
- Match the surrounding style: explanatory `<summary>` comments that say *why*, private setters on aggregates, `LoggerMessage` source-generated logging.
- Lock order rule (task 3): anything that locks both a `Documents` row and an outbox/sync row locks the `Documents` row **first**.
- Commit after each task; messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never stage `docs/superpowers/plans/2026-10-05-multi-project.md`, `docs/superpowers/specs/2026-10-05-multi-project-design.md` or `src/DocPro.Core/NaturalStringComparer.cs` — they are the user's uncommitted work.

## Review Focus

- **Save & New pressed between two files of a running attach** — the remaining files must go to the record the attach started on (or stop), never to the fresh blank record. Pinned in Task 5 Step 3 (attach loop captures its target record) and Task 5 Step 6 (manual check).
- **Database running with READ_COMMITTED_SNAPSHOT on** (Azure SQL's default) — the worker's version check must still see the cataloguer's uncommitted update. Pinned in Task 3 Step 3 (a second test class runs the drain test on an RCSI database).
- **A gate operation that throws** — the gate must be free again, or the screen locks up for good. Pinned in Task 5 Step 1 (`A_failing_operation_frees_the_gate`).
- **Autosave timer firing after the component is disposed** (user navigated away) — must neither throw nor save. Pinned in Task 5 Step 1 (`After_dispose_operations_are_dropped_silently`).
- **The same scan path with different casing or trailing spaces** — must count as the same scan, matching the existing case-insensitive "already used" check. Pinned in Task 4 Step 1 (`A_scan_path_differing_only_in_case_is_the_same_scan`).

---

### Task 1: One worker round at a time across instances (problem 5)

**Files:**
- Create: `src/DocPro.Data/Publishing/SqlApplicationLock.cs`
- Modify: `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs` (`ProcessDueRowsAsync`, `Log`)
- Modify: `src/DocPro.Data/Publishing/ReconciliationWorker.cs` (`RunIfDueAsync`, `Log`)
- Test: `tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs`, `tests/DocPro.Data.IntegrationTests/ReconciliationWorkerTests.cs`

**Interfaces:**
- Produces:
  - `internal static class SqlApplicationLock { public static Task<IAsyncDisposable?> TryAcquireAsync(DocProDbContext db, string resource, CancellationToken cancellationToken); }` — returns `null` when another session holds the lock.
  - `internal const string PublishingOutboxWorker.LockResource = "DocPro:PublishingOutbox";`
  - `internal const string ReconciliationWorker.LockResource = "DocPro:Reconciliation";`

- [ ] **Step 1: Write the failing tests**

In `PublishingOutboxWorkerTests`:

```csharp
/// <summary>IIS overlapped recycling runs two workers for a moment; only one may push.</summary>
[Fact]
public async Task A_tick_is_skipped_while_another_instance_holds_the_publishing_lock()
{
    _target.PublishAsync(Snapshot, Arg.Any<CancellationToken>()).Returns(new PublishResult(true, "77", null, []));
    var document = await AddRecordAsync();
    await QueueAsync(document.Id, SyncOperation.Publish);

    await using (var other = _database.CreateDbContext(projectId: null))
    await using (var held = await SqlApplicationLock.TryAcquireAsync(other, PublishingOutboxWorker.LockResource, Ct))
    {
        Assert.NotNull(held);
        await TickAsync();
        await _target.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
    }

    await TickAsync();
    await _target.ReceivedWithAnyArgs(1).PublishAsync(default!, Ct);
}
```

In `ReconciliationWorkerTests`, the same shape: hold `ReconciliationWorker.LockResource`, drive a due pass (use that class's existing helper that makes a pass due), assert the reconciliation service/target was not called, release, run again, assert it was called once.

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-method "*lock*"`
Expected: FAIL to compile — `SqlApplicationLock` / `LockResource` don't exist.

- [ ] **Step 3: Implement `SqlApplicationLock.TryAcquireAsync`**

Open the context's connection (`db.Database.OpenConnectionAsync`), run `sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0` and read its return code (`>= 0` acquired). On failure close the connection and return `null`. The returned disposable runs `sp_releaseapplock @Resource, @LockOwner = 'Session'` and closes the connection. Session-owned, not transaction-owned, because a tick spans several `SaveChanges` and network calls (spec §5).

- [ ] **Step 4: Take the lock in both workers**

`PublishingOutboxWorker.ProcessDueRowsAsync`: before listing projects, create an unscoped `AsyncServiceScope`, resolve `DocProDbContext`, `TryAcquireAsync(db, LockResource, ct)`; if `null`, log `Log.TickSkipped` (Debug, "Outbox tick skipped: another instance holds the publishing lock.") and return; otherwise hold it (`await using`) for the whole tick. Same in `ReconciliationWorker.RunIfDueAsync`, after the window check, with `Log.RunSkipped`.

- [ ] **Step 5: Run the worker test classes**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*WorkerTests"`
Expected: PASS (new and existing).

- [ ] **Step 6: Commit**

```bash
git add src/DocPro.Data/Publishing/SqlApplicationLock.cs src/DocPro.Data/Publishing/PublishingOutboxWorker.cs src/DocPro.Data/Publishing/ReconciliationWorker.cs tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs tests/DocPro.Data.IntegrationTests/ReconciliationWorkerTests.cs
git commit -m "Let only one instance run a publishing or reconciliation round at a time"
```

---

### Task 2: Publishing status moves to its own table (problem 2b)

**Files:**
- Create: `src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs`
- Create: `src/DocPro.Data/Migrations/<timestamp>_MovePublishingStatusToOwnTable.cs` (+ Designer, snapshot update — generated)
- Create: `tests/DocPro.Data.IntegrationTests/MovePublishingStatusMigrationTests.cs`
- Modify: `src/DocPro.Data/Cataloguing/Document.cs` (remove `ExternalItemId`, `SyncState`, `LastSyncedPayloadHash`, `LastSyncedAt`; add `Sync`; `CanChangeTemplate`, `MarkSync*`, `RecordSyncOutcome`, `AcceptSaved`)
- Modify: `src/DocPro.Data/Configurations/DocumentConfiguration.cs`
- Modify every reader the compiler flags: `DocumentService.cs`, `CategoryService.cs:197`, `ProjectSettingsGuard.cs:22`, `PublishingSchemaImportService.cs:63`, `ReconciliationService.cs:59-70`, `SyncAdministrationService.cs:72,116`, `PublishingOutboxWorker.cs`, `DocumentEntry.razor:62`, and existing tests that read `stored.SyncState` etc.
- Test: `tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class DocumentSyncStatus { public SyncState State { get; private set; } public string? ExternalItemId { get; private set; } public string? LastSyncedPayloadHash { get; private set; } public DateTimeOffset? LastSyncedAt { get; private set; } }` with `internal` mutators `MarkPending()`, `MarkFailed()`, `MarkNotPublishable()`, `RecordOutcome(string? externalItemId, SyncState state, string? payloadHash, DateTimeOffset now)`, `RecordSupersededPush(string? externalItemId, string? payloadHash)` (keeps `State`, sets the id and hash, leaves `LastSyncedAt`), `CopyFrom(DocumentSyncStatus other)`.
  - `Document.Sync` (`public DocumentSyncStatus Sync { get; private set; } = new();`), and `Document.RecordSupersededPush(string? externalItemId, string? payloadHash)` delegating to it. `MarkSyncPending/MarkSyncFailed/MarkNotPublishable/RecordSyncOutcome` keep their names and signatures and delegate to `Sync`.
  - Readers use `d.Sync.State`, `d.Sync.ExternalItemId`, `d.Sync.LastSyncedPayloadHash`, `d.Sync.LastSyncedAt`. `DocumentSummary.SyncState` stays (projected from `d.Sync.State`).
  - Table `DocumentSyncStatuses`, PK/FK `DocumentId` → `Documents.Id`, not temporal. Column max lengths as today: `ExternalItemId` 100, `LastSyncedPayloadHash` 64.

- [ ] **Step 1: Write the failing tests (they decide the mapping)**

In `PublishingOutboxWorkerTests` (add a `DocumentService` built like `DocumentServiceTests` does):

```csharp
/// <summary>Spec §4.2: the worker writes only the sync table, so it can't invalidate the copy a cataloguer holds.</summary>
[Fact]
public async Task A_sync_outcome_leaves_the_record_row_version_alone()
{
    _target.PublishAsync(Snapshot, Arg.Any<CancellationToken>()).Returns(new PublishResult(true, "77", null, []));
    var document = await AddRecordAsync();
    await QueueAsync(document.Id, SyncOperation.Publish);
    var before = (await RecordAsync(document.Id)).RowVersion;

    await TickAsync();

    var stored = await RecordAsync(document.Id);
    Assert.Equal(SyncState.Synced, stored.Sync.State);
    Assert.Equal("77", stored.Sync.ExternalItemId);
    Assert.Equal(before, stored.RowVersion);
}

[Fact]
public async Task A_cataloguer_copy_loaded_before_a_sync_still_saves_after_it()
{
    _target.PublishAsync(Snapshot, Arg.Any<CancellationToken>()).Returns(new PublishResult(true, "77", null, []));
    var document = await AddRecordAsync();
    await QueueAsync(document.Id, SyncOperation.Publish);
    var onScreen = (await _documents.GetAsync(document.Id, Ct))!;

    await TickAsync();
    onScreen.Rename("Αλλαγή μετά τον συγχρονισμό");
    await _documents.SaveAsync(onScreen, "cataloguer", Ct);

    Assert.Equal("Αλλαγή μετά τον συγχρονισμό", (await RecordAsync(document.Id)).Title);
}
```

Rewrite the existing assertions on `stored.SyncState` / `ExternalItemId` / `LastSyncedPayloadHash` / `LastSyncedAt` across the integration tests to `stored.Sync.*`.

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*PublishingOutboxWorkerTests"`
Expected: FAIL to compile — `Document.Sync` doesn't exist.

- [ ] **Step 3: Add `DocumentSyncStatus`, change `Document`, map it**

`DocumentConfiguration`: `builder.OwnsOne(d => d.Sync, s => { s.ToTable("DocumentSyncStatuses"); s.WithOwner().HasForeignKey("DocumentId"); s.Property(x => x.State).HasColumnName("SyncState"); … max lengths … });` and `builder.Navigation(d => d.Sync).IsRequired();`. Remove the two old `HasMaxLength` lines. `AcceptSaved` calls `Sync.CopyFrom(saved.Sync)`. Update `CopyEditableStateFrom`'s comment (the sync columns now live elsewhere). Fix every compile error in readers by switching to `Sync.*`.

**Fallback:** if EF refuses an owned type in its own table next to the temporal `Documents`, or Step 1's row-version test fails because EF touches the owner row, switch to a plain 1:1 entity (`DbSet<DocumentSyncStatus>`, `HasOne(d => d.Sync).WithOne().HasForeignKey<DocumentSyncStatus>("DocumentId")`, `Navigation(d => d.Sync).AutoInclude()`). The public API above doesn't change.

- [ ] **Step 4: Generate the migration and add the data copy**

Run the migration command with name `MovePublishingStatusToOwnTable`. Edit `Up` so that between `CreateTable` and the four `DropColumn`s it runs:

```sql
INSERT INTO [DocumentSyncStatuses] ([DocumentId], [SyncState], [ExternalItemId], [LastSyncedPayloadHash], [LastSyncedAt])
SELECT [Id], [SyncState], [ExternalItemId], [LastSyncedPayloadHash], [LastSyncedAt] FROM [Documents];
```

(every row, soft-deleted included). `Down` mirrors it: add the columns back, `UPDATE d SET … FROM [Documents] d JOIN [DocumentSyncStatuses] s ON s.[DocumentId] = d.[Id]`, drop the table.

- [ ] **Step 5: Write the migration test**

`MovePublishingStatusMigrationTests`, following `AddProjectsMigrationTests`: migrate a fresh database to the migration before this one, insert (raw SQL) a project, the lookups a document needs and two documents — one synced (`SyncState` = Synced, `ExternalItemId` "77", a 64-char hash, a timestamp), one soft-deleted with `ExternalItemId` "78" — then `MigrateAsync()` and assert:

```csharp
Assert.Equal(SyncState.Synced, synced.Sync.State);
Assert.Equal("77", synced.Sync.ExternalItemId);
Assert.Equal(hash, synced.Sync.LastSyncedPayloadHash);
Assert.Equal(syncedAt, synced.Sync.LastSyncedAt);
Assert.Equal("78", deleted.Sync.ExternalItemId); // read with IgnoreQueryFilters
```

- [ ] **Step 6: Run everything touched**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj` then `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj` then `dotnet build src/DocPro.Web`
Expected: all PASS, build with no new warnings (CI treats warnings as errors).

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Data src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor tests/DocPro.Data.IntegrationTests tests/DocPro.Data.Tests
git commit -m "Move publishing status off the record so syncs never invalidate a cataloguer's copy"
```

---

### Task 3: Edits during a push are always re-queued; ingest no longer blocks re-syncs (problems 6, 7)

**Files:**
- Modify: `src/DocPro.Data/Cataloguing/DocumentService.cs` (`SaveAsync`, `EnqueueResyncIfNeededAsync`)
- Modify: `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs` (`ProcessRowAsync`)
- Create: `tests/DocPro.Data.IntegrationTests/OutboxRaceUnderSnapshotIsolationTests.cs`
- Test: `tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs`, `tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs`

**Interfaces:**
- Consumes: `Document.RecordSupersededPush(string? externalItemId, string? payloadHash)` (Task 2), `PublishingOutboxWorker.LockResource` (Task 1).
- Produces: nothing new for later tasks.

- [ ] **Step 1: Write the failing deterministic tests**

`PublishingOutboxWorkerTests`:

```csharp
/// <summary>Spec problem 6: an edit saved while its record is being pushed must reach the target.</summary>
[Fact]
public async Task An_edit_saved_while_its_record_is_being_pushed_is_queued_again_not_marked_synced()
{
    var document = await AddRecordAsync();
    var onScreen = (await _documents.GetAsync(document.Id, Ct))!;
    _target.PublishAsync(Snapshot, Arg.Any<CancellationToken>()).Returns(async _ =>
    {
        onScreen.Rename("Αλλαγή κατά την αποστολή");
        await _documents.SaveAsync(onScreen, "cataloguer", Ct);
        return new PublishResult(true, "77", null, []);
    });
    await QueueAsync(document.Id, SyncOperation.Publish);

    await TickAsync();

    var stored = await RecordAsync(document.Id);
    Assert.Equal(SyncState.Pending, stored.Sync.State);
    Assert.Equal("77", stored.Sync.ExternalItemId);
    var rows = await RowsAsync(); // all outbox rows, oldest first
    Assert.Equal([SyncOutboxState.Completed, SyncOutboxState.Pending], rows.Select(r => r.State));
    Assert.Equal(SyncOperation.Update, rows[1].Operation);
}
```

(For this test the record must count as queued for the cataloguer's save — mark it Pending the way `PublishAsync` would, or publish it through `_documents.PublishAsync` with the target configured, so the save sees the worker's Pending row.)

`DocumentServiceTests`:

```csharp
/// <summary>Spec problem 7: a scan upload waiting out its backoff must not swallow metadata edits.</summary>
[Fact]
public async Task SaveAsync_of_a_synced_record_with_only_media_pending_queues_an_update()
{
    var document = await AddSyncedAsync();
    await QueueRowAsync(document.Id, SyncOperation.IngestMedia); // Pending

    document.Rename("Αλλαγή");
    await _service.SaveAsync(document, "cataloguer", Ct);

    var rows = await OutboxAsync();
    Assert.Contains(rows, r => r.Operation == SyncOperation.Update && r.State == SyncOutboxState.Pending);
    Assert.Equal(SyncState.Pending, document.Sync.State);
}
```

- [ ] **Step 2: Write the failing drain test**

`PublishingOutboxWorkerTests` — reconfigure `_snapshots.BuildAsync` for this test to read the record's current title from the database, and capture the title of every `PublishAsync`/`UpdateAsync` the target receives:

```csharp
/// <summary>Whatever the interleaving, once the queue drains the target holds the latest title and the record says Synced.</summary>
[Fact]
public async Task Concurrent_edits_and_ticks_always_end_with_the_latest_title_pushed()
{
    var document = await AddSyncedRecordAsync(); // published + one tick
    for (var i = 0; i < 30; i++)
    {
        var copy = (await _documents.GetAsync(document.Id, Ct))!;
        copy.Rename($"Έκδοση {i}");
        await Task.WhenAll(_documents.SaveAsync(copy, "cataloguer", Ct), TickAsync());
    }

    await DrainAsync(); // advance 31 min + tick, until no Pending rows (max 20 rounds)

    var stored = await RecordAsync(document.Id);
    Assert.Equal(SyncState.Synced, stored.Sync.State);
    Assert.Equal(stored.Title, _pushedTitles[^1]);
}
```

Create `OutboxRaceUnderSnapshotIsolationTests` with the same arrangement and this one test, whose `InitializeAsync` runs `ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE` on its own database (`GetEmptyDatabaseAsync(nameof(OutboxRaceUnderSnapshotIsolationTests))`). Shared arrangement may move into a small helper both classes use; keep it in the test project.

- [ ] **Step 3: Run to verify failure**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*PublishingOutboxWorkerTests"` and `… --filter-class "*DocumentServiceTests"`
Expected: the deterministic test FAILS (`Synced` instead of `Pending`); the media test FAILS (no Update row); the drain tests fail or are flaky — they must be reliably green after Step 5.

- [ ] **Step 4: Reorder `DocumentService.SaveAsync` inside one transaction**

Inside `BeginTransactionAsync`: copy editable state + `RecordModification` → `SaveWithConcurrencyCheckAsync` (the `UPDATE Documents` takes the row lock) → `EnqueueResyncIfNeededAsync` (now checked *after* the lock) → `SaveChangesAsync` → `CommitAsync` → `AcceptSaved(tracked)`. `EnqueueResyncIfNeededAsync` counts only Pending rows whose `Operation is SyncOperation.Publish or SyncOperation.Update`; update its `<summary>` to say why ingest rows don't count.

- [ ] **Step 5: Check the version at the worker's write-back**

In `ProcessRowAsync`, for `Publish`/`Update` rows whose outcome succeeded, wrap the write-back in `BeginTransactionAsync` and first read the current version with a locking read:

```sql
SELECT [RowVersion] AS [Value] FROM [Documents] WITH (UPDLOCK, READCOMMITTEDLOCK) WHERE [Id] = {document.Id}
```

Compare with `document.RowVersion` as loaded at the top of `ProcessRowAsync` (before the snapshot was built). Equal → `RecordSyncOutcome` as today. Different → `document.RecordSupersededPush(outcome.ExternalItemId, outcome.PayloadHash)`, add a Pending `Update` outbox row (`NextAttemptAt = now`, `CreatedAt = now`), complete the current row. `READCOMMITTEDLOCK` is what makes this block on a cataloguer's uncommitted update under RCSI. Unpublish, ingest and failure paths are unchanged. Add a comment naming the lock-order rule.

- [ ] **Step 6: Run the integration suite**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`
Expected: PASS. Then run the two drain tests 5 more times (`--filter-method "*latest_title*"`); expected: PASS every time.

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Data/Cataloguing/DocumentService.cs src/DocPro.Data/Publishing/PublishingOutboxWorker.cs tests/DocPro.Data.IntegrationTests
git commit -m "Re-queue edits made during a push and stop media rows from swallowing re-syncs"
```

---

### Task 4: The database refuses a second active claim on a scan (problem 3)

**Files:**
- Create: `src/DocPro.Data/Cataloguing/ScanAlreadyAttachedException.cs`
- Create: `src/DocPro.Data/Migrations/<timestamp>_OneActiveClaimPerScan.cs` (+ generated files)
- Create: `tests/DocPro.Data.IntegrationTests/OneActiveClaimPerScanMigrationTests.cs`
- Modify: `src/DocPro.Data/Cataloguing/DocumentFile.cs` (`IsReleased`)
- Modify: `src/DocPro.Data/Cataloguing/Document.cs` (`SoftDelete` releases scans)
- Modify: `src/DocPro.Data/Configurations/DocumentFileConfiguration.cs`
- Modify: `src/DocPro.Data/Cataloguing/DocumentService.cs` (`DeleteAsync` loads files; `AddFileAsync` translates the duplicate key)
- Modify: `src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor` (attach loop catches it)
- Test: `tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs`

**Interfaces:**
- Produces:
  - `public bool DocumentFile.IsReleased { get; set; }`
  - `public sealed class ScanAlreadyAttachedException(string relativePath) : Exception { public string RelativePath { get; } }`
  - `IDocumentService.AddFileAsync` documents that it throws `ScanAlreadyAttachedException` when another active record holds the path.
  - Shadow property `RelativePathHash` (`binary(32)`), computed persisted: `CAST(HASHBYTES('SHA2_256', UPPER(RTRIM([RelativePath]))) AS binary(32))`; unique index `IX_DocumentFiles_ProjectId_RelativePathHash` on (`ProjectId`, `RelativePathHash`) filtered `[IsReleased] = 0`.

- [ ] **Step 1: Write the failing tests**

`DocumentServiceTests` (helper `ScanAt(path)` builds a `DocumentFile` with that `RelativePath`):

```csharp
[Fact]
public async Task Two_records_attaching_the_same_scan_at_once_end_with_one_owner()
{
    var a = await AddDraftAsync();
    var b = await AddDraftAsync();

    var results = await Task.WhenAll(
        Attempt(() => _service.AddFileAsync(a.Id, ScanAt("batch/001.jpg"), Ct)),
        Attempt(() => _service.AddFileAsync(b.Id, ScanAt("batch/001.jpg"), Ct)));

    Assert.Single(results, r => r is null);                          // one succeeded
    Assert.Single(results, r => r is ScanAlreadyAttachedException);  // one refused, typed
    var owners = await _service.FindDocumentIdsByFilePathsAsync(["batch/001.jpg"], Ct);
    Assert.Single(owners);
}

[Fact]
public async Task A_scan_path_differing_only_in_case_is_the_same_scan()
{
    var a = await AddDraftAsync();
    var b = await AddDraftAsync();
    await _service.AddFileAsync(a.Id, ScanAt("batch/001.jpg"), Ct);

    await Assert.ThrowsAsync<ScanAlreadyAttachedException>(() => _service.AddFileAsync(b.Id, ScanAt("Batch/001.JPG "), Ct));
}

[Fact]
public async Task Deleting_a_record_frees_its_scans_for_another_record()
{
    var a = await AddDraftAsync();
    var b = await AddDraftAsync();
    await _service.AddFileAsync(a.Id, ScanAt("batch/001.jpg"), Ct);

    await _service.DeleteAsync(a.Id, cancellationToken: Ct);
    var scans = await _service.AddFileAsync(b.Id, ScanAt("batch/001.jpg"), Ct);

    Assert.Single(scans);
}
```

(`Attempt` returns the exception thrown, or `null` on success. Run the race test body in a loop of 20 with fresh records and paths if a single attempt doesn't reliably overlap.)

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*DocumentServiceTests"`
Expected: FAIL to compile (`ScanAlreadyAttachedException`), then FAIL on two owners.

- [ ] **Step 3: Implement**

`DocumentFile.IsReleased`; `Document.SoftDelete` sets `IsReleased = true` on every file in `_files`; `DeleteAsync` loads the record with `Include(d => d.Files)`. Configuration: the shadow computed column and the filtered unique index as in Interfaces. `AddFileAsync`: `catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })` → `throw new ScanAlreadyAttachedException(file.RelativePath)`.

- [ ] **Step 4: Generate the migration and release existing deleted scans first**

Migration name `OneActiveClaimPerScan`. In `Up`, after adding `IsReleased` and the computed column and **before** `CreateIndex`:

```sql
UPDATE f SET f.[IsReleased] = 1
FROM [DocumentFiles] f JOIN [Documents] d ON d.[Id] = f.[DocumentId]
WHERE d.[IsDeleted] = 1;
```

Any other duplicate makes `CreateIndex` fail with SQL Server's duplicate-key error — by design (spec §5).

- [ ] **Step 5: Write the migration test**

`OneActiveClaimPerScanMigrationTests` (pattern of `AddProjectsMigrationTests`): migrate to the migration before this one; insert a soft-deleted record and a live record that both reference `batch/001.jpg`; `MigrateAsync()` succeeds; assert the deleted record's file has `IsReleased == true` and the live one's `false`.

- [ ] **Step 6: Screen treats the race like "already used"**

In `DocumentEntry.razor`'s attach loop, wrap `AddFileAsync` in `try … catch (ScanAlreadyAttachedException) { skippedCount++; }` so it lands in the existing `FilesAlreadyUsedToast`.

- [ ] **Step 7: Run and commit**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj`, `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`, `dotnet build src/DocPro.Web`
Expected: PASS, clean build.

```bash
git add src/DocPro.Data src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor tests/DocPro.Data.IntegrationTests
git commit -m "Let the database refuse a second active record claiming the same scan"
```

---

### Task 5: The entry screen runs one database operation at a time (problems 1, 2a, 4 single-screen)

**Files:**
- Create: `src/DocPro.Web/Components/Pages/Documents/EntryOperationGate.cs`
- Create: `tests/DocPro.Web.Tests/EntryOperationGateTests.cs`
- Modify: `src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor`

**Interfaces:**
- Produces: `internal sealed class EntryOperationGate : IDisposable { public bool IsBusy { get; } public Task RunAsync(Func<Task> operation); public Task<T?> RunAsync<T>(Func<Task<T>> operation); }` — FIFO-ish via `SemaphoreSlim(1, 1)`; after `Dispose`, `RunAsync` returns without running the operation (`default` for `T`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public async Task A_second_operation_waits_for_the_first_to_finish()
{
    using var gate = new EntryOperationGate();
    var release = new TaskCompletionSource();
    var order = new List<string>();

    var first = gate.RunAsync(async () => { order.Add("first-start"); await release.Task; order.Add("first-end"); });
    var second = gate.RunAsync(() => { order.Add("second"); return Task.CompletedTask; });
    await Task.Delay(50, TestContext.Current.CancellationToken);
    Assert.Equal(["first-start"], order);

    release.SetResult();
    await Task.WhenAll(first, second);
    Assert.Equal(["first-start", "first-end", "second"], order);
}

[Fact]
public async Task IsBusy_is_true_only_while_an_operation_runs() { /* false → true inside → false after */ }

[Fact]
public async Task A_failing_operation_frees_the_gate()
{
    using var gate = new EntryOperationGate();
    await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync(() => throw new InvalidOperationException()));
    Assert.False(gate.IsBusy);
    var ran = false;
    await gate.RunAsync(() => { ran = true; return Task.CompletedTask; });
    Assert.True(ran);
}

[Fact]
public async Task After_dispose_operations_are_dropped_silently()
{
    var gate = new EntryOperationGate();
    gate.Dispose();
    var ran = false;
    await gate.RunAsync(() => { ran = true; return Task.CompletedTask; });
    Assert.False(ran);
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj --filter-class "*EntryOperationGateTests"`
Expected: FAIL to compile.

- [ ] **Step 3: Implement the gate, then wire it into `DocumentEntry.razor`**

One `EntryOperationGate` field per component, disposed in `DisposeAsync`. Run through it:
- `EnsureDocumentPersistedAsync`: the `IsUnsavedNewRecord` check **and** `AddAsync` together inside one `RunAsync`; only the call that actually inserted rewrites the URL.
- `SaveCoreAsync`: the `DocumentService.SaveAsync` call.
- `PublishAsync`: the `DocumentService.PublishAsync` call (not around `SaveCoreAsync` — the gate isn't re-entrant).
- Attach loop: each `AddFileAsync` call. The used-elsewhere lookup and the signature check stay outside. At the top of `OnStorageFilesSelectedAsync` capture `var target = document;` and use `target.Id`; before each file, stop the loop if `!ReferenceEquals(document, target)`; apply `ReplaceScans` only if `document` is still `target`.
- `OnDeleteFileRequestedAsync`, `OnReorderFilesAsync`: their service calls.
- Save, Publish, Save & New, Publish & New and Add-files buttons: `Enabled="@(!gate.IsBusy)"`. Form fields stay editable.

- [ ] **Step 4: Tie each autosave to its record**

`ScheduleAutosave` captures `var scheduledFor = document;` and passes it to `AutosaveAfterDelayAsync(Document? scheduledFor, CancellationToken)`; inside `InvokeAsync` it returns without saving if `!ReferenceEquals(document, scheduledFor)`. `StartNextRecordAsync` and `LoadAsync` cancel and dispose `autosaveCts` first. Queued autosaves still run (spec §5): don't drop them.

- [ ] **Step 5: Run tests and build**

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj` and `dotnet build src/DocPro.Web`
Expected: PASS, clean build.

- [ ] **Step 6: Manual check in the running app**

Start the app (`run` skill or `dotnet run --project src/DocPro.AppHost`). On `/…/documents/new`:
(a) type a title and click Add files within 2 s, then attach 3 images;
(b) on another new record, press Ctrl+S repeatedly while typing;
(c) start attaching 10 images and press Save & New while it runs.
Then query: `SELECT Title, COUNT(*) FROM Documents WHERE IsDeleted = 0 GROUP BY Title HAVING COUNT(*) > 1` returns nothing; no "άλλαξε από άλλον χρήστη" error appeared; the record from (c) holds all its scans (or the rest were stopped) and the new blank record holds none.

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Web/Components/Pages/Documents/EntryOperationGate.cs src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor tests/DocPro.Web.Tests/EntryOperationGateTests.cs
git commit -m "Run the entry screen's database operations one at a time"
```

---

### Task 6: Whole-branch verification

- [ ] **Step 1: Run every test project**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj`, `…/DocPro.Data.IntegrationTests/…`, `…/DocPro.DynamicForms.Tests/…`, `…/DocPro.Publishing.OmekaS.Tests/…`, `…/DocPro.Storage.Tests/…`, `…/DocPro.Web.Tests/…`
Expected: all PASS.

- [ ] **Step 2: Confirm each problem's test fails without its fix**

For problems 1–5 and 7, temporarily revert only the fix (`git stash` the relevant hunk or check out the file from `main`) and confirm its test fails; for problem 6 revert only Task 3 Step 5 and confirm the deterministic and drain tests fail. Restore after each check. Record the results in the final report.

- [ ] **Step 3: Apply to the dev database — ask the user first**

The two migrations change the user's demo database. Ask before running the app or `dotnet ef database update` against it. If `OneActiveClaimPerScan` fails with a duplicate key, report it; the agreed remedy is resetting that database (spec §5) — the user decides.
