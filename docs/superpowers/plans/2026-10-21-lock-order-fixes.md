# Lock Order Fixes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Bring the three remaining paths that write sync/outbox rows — `DocumentService.PublishAsync`, `SyncAdministrationService.BackfillAsync` and `SyncAdministrationService.RequeueAsync` (Retry / Retry all) — under the lock order rule, so none of them can deadlock (SQL 1205) against a save, attach, reclassify or worker push on the same record; then make any deadlock a plain failure in the stress test.

**Architecture:** Each path follows the shape `DocumentService.SaveAsync` already has: open a transaction, lock the `Documents` row(s) first, re-decide under the lock from what the database holds now, write the sync/outbox rows in a second `SaveChanges`, commit. Publish locks by saving its status change on its own; the admin paths lock with a new `DocumentRowLocks.LockAsync` helper (`UPDLOCK, READCOMMITTEDLOCK`, ascending Id). A shared test interceptor checks the statement order.

**Tech Stack:** .NET 10 / C# 14, EF Core 10 (SQL Server), xUnit v3 on Microsoft.Testing.Platform, Testcontainers SQL Server, NSubstitute, FakeTimeProvider.

**Spec:** none written — the design was approved in chat on 2026-10-21. It is restated here:
- The rule is the one in `src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs` (concurrent-save spec §4.5): anything that locks both a `Documents` row and a `DocumentSyncStatuses`/`SyncOutboxes` row locks the `Documents` row first, inside the transaction that then touches the rest. A single `SaveChanges` across both does not guarantee the order.
- Scope (user's decision): `PublishAsync` **and** both admin paths.
- The stress test's "known issue" category goes away (user's decision): any SQL 1205 deadlock counts as a failure.
- Our calls: multi-row locks are taken in ascending Id order; the proof is a statement-order test per path (see Task 1), which may pass on today's code if EF happens to order correctly — then it stands as a regression guard and the commit says so; work continues on `fix/concurrent-save-safety`.

## Global Constraints

- Target `net10.0` / C# 14; add no NuGet packages.
- Tests: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj [--filter-class "<pattern>"] [--filter-method "<pattern>"]`. Docker must be running.
- No schema change, no migration.
- No new user-facing strings; the existing Greek messages stay as they are.
- No id list passed to an EF `Contains` in these paths (SQL Server's 2,100-parameter limit). The only id list sent to SQL goes through `DocumentRowLocks.LockAsync`, as one JSON parameter.
- Match the surrounding style: `<summary>` comments that say *why*, citing "the lock order rule (see `DocumentSyncStatus`)" the way `DocumentService.DeleteAsync` and `CategoryService.ReclassifyAsync` do.
- Commit after each task; messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never stage `docs/superpowers/plans/2026-10-05-multi-project.md`, `docs/superpowers/specs/2026-10-05-multi-project-design.md` or `src/DocPro.Core/NaturalStringComparer.cs` — they are the user's uncommitted work.

## Review Focus

- **Two admins press Backfill at the same moment** — each record is queued once (one Publish + one IngestMedia row), not twice. Pinned in Task 2 Step 1 (`A_backfill_racing_another_queues_each_record_once`).
- **A record soft-deleted between Backfill's first read and its lock** — not queued. Pinned in Task 2 Step 1 (`A_record_deleted_while_the_backfill_ran_is_not_queued`).
- **Retry pressed on a row a concurrent Retry/Retry all already put back** — returns `false` and doesn't reset the row a second time. Pinned in Task 3 Step 1 (`Retrying_a_row_another_admin_just_retried_returns_false`).
- **Backfill or Retry all over more than 2,100 records** — succeeds and covers them all. Pinned in Task 2 Step 1 and Task 3 Step 1 (the `..._more_than_one_statement_takes_parameters` tests).
- **A publish refused by validation, or from a stale copy** — nothing is written and no lock is left held. Already pinned by `PublishAsync_refuses_a_record_with_a_required_field_empty` and the existing row-version tests in `DocumentServiceTests`; Task 1 Step 4 runs them.

---

### Task 1: Publish locks the record before its sync rows

**Files:**
- Create: `tests/DocPro.Data.IntegrationTests/LockOrderLog.cs`
- Create: `tests/DocPro.Data.IntegrationTests/OnTransactionStarted.cs` (moved out of `DocumentServiceTests.cs:554`)
- Modify: `src/DocPro.Data/Cataloguing/DocumentService.cs:186-225` (`PublishAsync`)
- Modify: `src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs:13-21` (the rule's list of paths)
- Test: `tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs`

**Interfaces:**
- Produces:
  - `internal sealed class LockOrderLog : DbCommandInterceptor` with `public void AssertDocumentsLockedBeforeSyncWrites()`. It records every executed command (reader, non-query, scalar — async and sync overrides) as `(string CommandText, DbTransaction? Transaction)` in order. The assertion, over the commands' texts in order:
    - the **Documents lock** is the first occurrence of `UPDATE [Documents]` or `[Documents] WITH (UPDLOCK, READCOMMITTEDLOCK)`;
    - a **sync write** is any occurrence of `UPDATE [DocumentSyncStatuses]`, `INSERT INTO [SyncOutboxes]`, `MERGE [SyncOutboxes]` or `UPDATE [SyncOutboxes]`;
    - fails if there is no sync write (the test set-up is wrong), if there is no Documents lock, if the first sync write comes before the Documents lock (in the same command, compare positions in the text), or if they are in different commands that don't share the same non-null `Transaction`.
    - Failure messages name which of these happened and include the logged SQL.
  - `internal sealed class OnTransactionStarted(Func<Task> action) : DbTransactionInterceptor` — unchanged behaviour, now shared by `DocumentServiceTests` and `SyncAdministrationServiceTests`.

- [ ] **Step 1: Move `OnTransactionStarted` into its own file, then write the failing test**

Delete the private nested copy from `DocumentServiceTests`; nothing else changes. Write `LockOrderLog` as specified above. Then, in `DocumentServiceTests`:

```csharp
/// <summary>
/// The lock order rule (see DocumentSyncStatus): one SaveChanges across the record, its sync
/// status and its outbox rows let EF write them in its own order, and a publish that wrote the
/// sync status first could deadlock an attach or save on the same draft.
/// </summary>
[Fact]
public async Task PublishAsync_locks_the_record_before_it_writes_its_sync_rows()
{
    UseTarget();
    var document = await AddDraftAsync();
    var log = new LockOrderLog();
    var service = new DocumentService(_database.WithInterceptors(log), _resolver, _clock);

    await service.PublishAsync(document, Schema(), Ct);

    log.AssertDocumentsLockedBeforeSyncWrites();
}
```

- [ ] **Step 2: Run it**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-method "*PublishAsync_locks_the_record_before_it_writes_its_sync_rows"`
Expected: FAIL, with the sync-status update or outbox insert logged ahead of `UPDATE [Documents]`. If it passes, EF happens to order correctly today: note that in the commit message ("regression guard; EF already wrote Documents first") and carry on.

- [ ] **Step 3: Rework `PublishAsync`**

Same signature. Order:
1. Load, the already-Published no-op, `EnsureRowVersionMatches`, `tracked.Publish(...)` — all unchanged and all before any transaction (a validation failure must not open one).
2. Ask `publishingTargetResolver.GetActiveAsync` **before** the transaction, so no row lock is held while it reads settings.
3. Begin the transaction; `SaveWithConcurrencyCheckAsync` (only the `Documents` row is dirty at this point — that `UPDATE` is the lock).
4. If a target is active: `MarkSyncPending`, `EnqueueSync(Publish)`, `EnqueueIngestIfNeededAsync` (its outbox read now happens under the lock); `db.SaveChangesAsync`.
5. Commit; `document.AcceptSaved(tracked)`.

Add a `<summary>` saying why it saves twice, in the voice of `SaveAsync`'s. Add `DocumentService.PublishAsync` to the list of paths in `DocumentSyncStatus.cs`'s lock order paragraph.

- [ ] **Step 4: Run the publish tests and the whole class**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*DocumentServiceTests"`
Expected: all pass, including the new test and the existing `PublishAsync_*` tests.

- [ ] **Step 5: Commit**

```bash
git add tests/DocPro.Data.IntegrationTests/LockOrderLog.cs tests/DocPro.Data.IntegrationTests/OnTransactionStarted.cs tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs src/DocPro.Data/Cataloguing/DocumentService.cs src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs
git commit -m "Lock the record before its sync rows when publishing"
```

---

### Task 2: Backfill locks the records before their sync rows

**Files:**
- Create: `src/DocPro.Data/Cataloguing/DocumentRowLocks.cs`
- Modify: `src/DocPro.Data/Publishing/SyncAdministrationService.cs:55-109` (`BackfillAsync`)
- Modify: `src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs` (list of paths)
- Test: `tests/DocPro.Data.IntegrationTests/SyncAdministrationServiceTests.cs`

**Interfaces:**
- Consumes: `LockOrderLog`, `OnTransactionStarted` (Task 1).
- Produces: `internal static class DocumentRowLocks { public static Task LockAsync(DocProDbContext db, IReadOnlyCollection<int> documentIds, CancellationToken cancellationToken); }`
  - Throws `InvalidOperationException` when `db.Database.CurrentTransaction` is null — the locks would be gone the moment the statement returned.
  - Sorts the ids ascending, serialises them with `System.Text.Json`, and runs, via `db.Database.SqlQuery<int>`:
    `SELECT [Id] AS [Value] FROM [Documents] WITH (UPDLOCK, READCOMMITTEDLOCK) WHERE [Id] IN (SELECT CAST([value] AS int) FROM OPENJSON({json})) ORDER BY [Id]`
  - Raw SQL, so it locks soft-deleted and other-project rows too; callers re-read through EF, which applies the filters.

- [ ] **Step 1: Write the failing tests**

Arrange published, never-synced records the way the existing backfill test does (`AddRecordAsync(arrange: d => d.Publish(Schema(), Start))`).

```csharp
/// <summary>The lock order rule (see DocumentSyncStatus), on the backfill path.</summary>
[Fact]
public async Task Backfill_locks_the_records_before_it_writes_their_sync_rows()
{
    await AddRecordAsync(arrange: d => d.Publish(Schema(), Start));
    var log = new LockOrderLog();

    await new SyncAdministrationService(_database.WithInterceptors(log), _resolver, _clock).BackfillAsync(Ct);

    log.AssertDocumentsLockedBeforeSyncWrites();
}

/// <summary>Two admins on the page at once: whoever locks second finds the record queued.</summary>
[Fact]
public async Task A_backfill_racing_another_queues_each_record_once()
{
    await AddRecordAsync(arrange: d => d.Publish(Schema(), Start));
    var racing = new SyncAdministrationService(
        _database.WithInterceptors(new OnTransactionStarted(() => _service.BackfillAsync(Ct))), _resolver, _clock);

    Assert.Equal(0, await racing.BackfillAsync(Ct));

    Assert.Equal([SyncOperation.Publish, SyncOperation.IngestMedia], (await OutboxAsync()).Select(o => o.Operation));
}

[Fact]
public async Task A_record_deleted_while_the_backfill_ran_is_not_queued()
{
    var document = await AddRecordAsync(arrange: d => d.Publish(Schema(), Start));
    var documents = new DocumentService(_database, _resolver, _clock);
    var racing = new SyncAdministrationService(
        _database.WithInterceptors(new OnTransactionStarted(() => documents.DeleteAsync(document.Id, cancellationToken: Ct))), _resolver, _clock);

    Assert.Equal(0, await racing.BackfillAsync(Ct));

    Assert.Empty(await OutboxAsync());
}

[Fact]
public async Task Backfill_queues_more_records_than_one_statement_takes_parameters()
{
    await AddPublishedRecordsAsync(2_500);

    Assert.Equal(2_500, await _service.BackfillAsync(Ct));
}
```

`OutboxAsync()` (rows ordered by Id) and `AddPublishedRecordsAsync(int count)` (one context, one `SaveChanges`, each record set up like `AddRecordAsync` does and then published) are new private helpers in this class, if not already there.

- [ ] **Step 2: Run them**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*SyncAdministrationServiceTests"`
Expected: `Backfill_locks_...` FAILS (no Documents lock is taken today); `A_backfill_racing_...` FAILS with four outbox rows; `A_record_deleted_...` FAILS with two rows. The 2,500 test may fail or pass depending on how EF 10 sends `queuedDocumentIds`; either way it must pass after Step 3.

- [ ] **Step 3: Write `DocumentRowLocks` and rework `BackfillAsync`**

Same public signature and return value (records queued). Order:
1. The resolver check, unchanged.
2. Candidate ids: published, `NotSynced`, with no Pending outbox row — the "no Pending row" check becomes a subquery (`!db.SyncOutboxes.Any(o => o.DocumentId == d.Id && o.State == SyncOutboxState.Pending)`), replacing the client-side `queuedDocumentIds` list. Return 0 if there are none.
3. Begin a transaction; `DocumentRowLocks.LockAsync(db, candidateIds, ...)`.
4. Re-run the same eligibility query under the lock (no id filter), load the tracked records, and keep only those whose id is in the locked set (a `HashSet<int>`, in memory). A record that became eligible after step 2 isn't locked, so it's left for the next backfill.
5. Queue as today (Pending + Publish row + IngestMedia row per record), `SaveChangesAsync`, commit, return the count.

Add `SyncAdministrationService.BackfillAsync` to the list in `DocumentSyncStatus.cs`.

- [ ] **Step 4: Run the class**

Same command as Step 2. Expected: all pass, the existing backfill tests included.

- [ ] **Step 5: Commit**

```bash
git add src/DocPro.Data/Cataloguing/DocumentRowLocks.cs src/DocPro.Data/Publishing/SyncAdministrationService.cs src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs tests/DocPro.Data.IntegrationTests/SyncAdministrationServiceTests.cs
git commit -m "Lock the records before their sync rows when backfilling"
```

---

### Task 3: Retry and Retry all lock the records before their sync rows

**Files:**
- Modify: `src/DocPro.Data/Publishing/SyncAdministrationService.cs` (`RetryAsync`, `RetryAllAsync`, `RequeueAsync`)
- Modify: `src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs` (list of paths)
- Test: `tests/DocPro.Data.IntegrationTests/SyncAdministrationServiceTests.cs`

**Interfaces:**
- Consumes: `DocumentRowLocks.LockAsync` (Task 2), `LockOrderLog`, `OnTransactionStarted` (Task 1).
- Produces: `private async Task<int> RequeueAsync(DocProDbContext db, Expression<Func<SyncOutbox, bool>> which, CancellationToken cancellationToken)` — returns the number of rows actually put back. `RetryAsync` passes `o => o.Id == outboxId` and returns `count == 1`; `RetryAllAsync` passes `o => true` and returns the count. Public signatures unchanged.

- [ ] **Step 1: Write the failing tests**

Use the class's existing `QueueAsync(documentId, operation, state, createdAt, error)` helper.

```csharp
/// <summary>The lock order rule (see DocumentSyncStatus), on the retry path.</summary>
[Fact]
public async Task Retry_locks_the_record_before_it_writes_its_sync_rows()
{
    var document = await AddRecordAsync(arrange: d => d.Publish(Schema(), Start));
    var outboxId = await QueueAsync(document.Id, SyncOperation.Publish, SyncOutboxState.Failed, Start, "HTTP 500");
    var log = new LockOrderLog();

    Assert.True(await new SyncAdministrationService(_database.WithInterceptors(log), _resolver, _clock).RetryAsync(outboxId, Ct));

    log.AssertDocumentsLockedBeforeSyncWrites();
}

[Fact]
public async Task Retrying_a_row_another_admin_just_retried_returns_false()
{
    var document = await AddRecordAsync(arrange: d => d.Publish(Schema(), Start));
    var outboxId = await QueueAsync(document.Id, SyncOperation.Publish, SyncOutboxState.Failed, Start, "HTTP 500");
    var racing = new SyncAdministrationService(
        _database.WithInterceptors(new OnTransactionStarted(() => _service.RetryAsync(outboxId, Ct))), _resolver, _clock);

    Assert.False(await racing.RetryAsync(outboxId, Ct));

    var row = Assert.Single(await OutboxAsync());
    Assert.Equal(SyncOutboxState.Pending, row.State);
}

[Fact]
public async Task Retry_all_requeues_more_failed_rows_than_one_statement_takes_parameters()
{
    foreach (var document in await AddPublishedRecordsAsync(2_500)) // returns the records
        await QueueAsync(document.Id, SyncOperation.Publish, SyncOutboxState.Failed, Start, "HTTP 500");

    Assert.Equal(2_500, await _service.RetryAllAsync(Ct));
}
```

If `AddPublishedRecordsAsync` doesn't return the records yet, change it to return `IReadOnlyList<Document>`. If queuing 2,500 rows one at a time is too slow (over ~20 s), add the rows in one context and one `SaveChanges` instead.

- [ ] **Step 2: Run them**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*SyncAdministrationServiceTests"`
Expected: `Retry_locks_...` FAILS (no Documents lock); `Retrying_a_row_another_admin_...` FAILS (returns true); the 2,500 test fails or passes depending on EF 10's `Contains` translation.

- [ ] **Step 3: Rework `RequeueAsync` and its two callers**

Order:
1. Document ids of the rows matching `which` and still `Failed` (distinct). Return 0 if there are none.
2. Begin a transaction; `DocumentRowLocks.LockAsync(db, documentIds, ...)` — rows for deleted records are locked too, which is harmless.
3. Under the lock, load the tracked rows matching `which` and still `Failed`, keeping only those whose record is in the locked set. A row another admin put back in the meantime is no longer `Failed` and drops out here. Also load the records to re-sync (rows other than `IngestMedia`, as today) through EF without an id-list `Contains`, e.g. a `Documents` query filtered by an `Any` over `SyncOutboxes` with the same predicate.
4. Reset the rows and mark the records Pending exactly as today; `SaveChangesAsync`; commit; return the number of rows reset.

Keep the existing comments on attempt-budget reset and the media rule. Add `SyncAdministrationService.RequeueAsync` to the list in `DocumentSyncStatus.cs`.

- [ ] **Step 4: Run the whole integration suite**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`
Expected: all pass. Then `dotnet test` on the solution: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/DocPro.Data/Publishing/SyncAdministrationService.cs src/DocPro.Data/Cataloguing/DocumentSyncStatus.cs tests/DocPro.Data.IntegrationTests/SyncAdministrationServiceTests.cs
git commit -m "Lock the records before their sync rows when retrying failed pushes"
```

---

### Task 4: The stress test counts any deadlock as a failure

**Files:**
- Modify: `docs/superpowers/specs/2026-10-20-concurrency-stress-test-design.md` (§6.1 lines ~148-156, §7 lines ~184-195)
- Modify: `docs/superpowers/plans/2026-10-20-concurrency-stress-test.md` (lines ~24, 32, 136-137, 147, 161, 276, 291, 294)

- [ ] **Step 1: Edit the spec**
  - §6.1: delete the **known issue** bullet; the **failure** bullet gains "any SQL 1205 deadlock".
  - §7: drop "other than the known issue below" from the Pass sentence; replace the "Known issue" paragraph with one sentence: the `PublishAsync` deadlock once carved out here was fixed before the run (`docs/superpowers/plans/2026-10-21-lock-order-fixes.md`), so a deadlock is a failure like any other.

- [ ] **Step 2: Edit the plan**
  - Outcome classes become `ok`, `expected`, `failure`; `classify` returns `'ok' | 'expected' | 'failure'` and drops the `overlap` signal; `act` screenshots on `failure`.
  - The Review Focus bullet about misfiling the known issue is replaced by: **A deadlock dismissed as load noise** — any 1205 in the app log or a lost circuit is a failure; pinned in Task 3 Step 3.
  - The `classify` example that returned `known-issue` now returns `failure`; delete the "known-issue rule" sentence in Task 3 Step 3.
  - Round C is "`ok` or `expected`, never `failure`".
  - The report loses the "Known issue" heading and the `PASS — known issue hit N×` verdict.

- [ ] **Step 3: Verify**

Run: `grep -n -i "known-issue\|known issue" docs/superpowers/specs/2026-10-20-concurrency-stress-test-design.md docs/superpowers/plans/2026-10-20-concurrency-stress-test.md`
Expected: no output.

- [ ] **Step 4: Commit**

```bash
git add docs/superpowers/specs/2026-10-20-concurrency-stress-test-design.md docs/superpowers/plans/2026-10-20-concurrency-stress-test.md docs/superpowers/plans/2026-10-21-lock-order-fixes.md
git commit -m "Count any deadlock as a stress-test failure now the publish deadlock is fixed"
```
