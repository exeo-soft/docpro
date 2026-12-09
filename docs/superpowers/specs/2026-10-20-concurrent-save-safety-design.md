# Concurrent save safety — design

**Date:** 2026-10-20
**Branch:** `fix/concurrent-save-safety`
**Status:** Approved

## 1. Why

We are about to stress-test the cataloguing screen: several browsers at once, creating records
from a folder of images on the FTPS share. Reading the save path before that test turned up
problems that make a parallel run fail or quietly corrupt data. Omeka S is out of scope — it is
an external service; what matters is that **saving never fails and the database stays
consistent**. These fixes come first; the Playwright stress test is a separate, follow-up piece
of work that will confirm them under load.

Everything is still in development — there are no live client databases to migrate.

## 2. The problems

| # | Problem | Where |
|---|---|---|
| 1 | **A new record can be inserted twice.** The screen treats a record as new while `Id == 0`, and the id only arrives when the first insert returns. Any second action started meanwhile — the 2-second autosave firing, a Save click, attaching files — calls `AddAsync` again with the same instance. Nothing on the screen is disabled while a save runs. | `DocumentEntry.razor` `EnsureDocumentPersistedAsync`; `Document.IsUnsaved` |
| 2a | **The screen trips over its own saves.** Two `SaveCoreAsync` calls from the same screen (autosave + Save, autosave + Publish) both read the same row version; the second fails with "Η καταχώρηση άλλαξε από άλλον χρήστη" although nobody else touched it. | `DocumentEntry.razor` `SaveCoreAsync`, `PublishAsync` |
| 2b | **The publisher bumps the record's row version.** After pushing, `PublishingOutboxWorker` writes `ExternalItemId`/`SyncState`/`LastSyncedPayloadHash`/`LastSyncedAt` onto the `Documents` row. That changes `RowVersion`, so a cataloguer editing an already-published record gets the "changed by another user" error on their next autosave, roughly 10 s after their previous one, and their typing is not saved until they refresh. | `Document.RecordSyncOutcome`, `MarkSyncFailed`, `MarkNotPublishable`; worker |
| 3 | **One scan can be attached to two records.** The attach flow checks "used elsewhere?", then reads every candidate file over the share to verify its signature, then inserts — a wide check-then-insert window. Nothing in the schema prevents two rows with the same path. | `DocumentEntry.razor` attach loop; `DocumentFileConfiguration` |
| 4 | **Scan order can collide.** `AddFileAsync` computes `Max(SortOrder) + 1`; two concurrent adds to one record get the same number. | `DocumentService.AddFileAsync` |
| 5 | **Two publishers can run at once.** IIS overlapped recycling (or a second instance) runs a second `PublishingOutboxWorker`; both read the same Pending rows and process them. | `PublishingOutboxWorker.ProcessProjectAsync` |
| 6 | **An edit saved while its record is being pushed is recorded as synced but never sent** *(becomes reachable once 4.2 lands).* The worker builds its snapshot and pushes while its row is still Pending; a cataloguer save in that window sees the Pending row and queues nothing. Today the worker's write-back fails on `Documents.RowVersion` and the retry carries the edit; after 4.2 the write-back succeeds and records `Synced` with the old snapshot's hash. | `PublishingOutboxWorker.ProcessRowAsync`; `DocumentService.EnqueueResyncIfNeededAsync` |
| 7 | **A pending media ingest suppresses metadata re-syncs** *(pre-existing, not a concurrency bug).* `EnqueueResyncIfNeededAsync` treats any Pending row — including an `IngestMedia` row that may sit in backoff for up to 30 minutes — as "already queued", so metadata edits to a published record are neither queued nor marked Pending meanwhile. | `DocumentService.EnqueueResyncIfNeededAsync` |

Checked and **not** a problem: Save and Publish write the record and their outbox row in one
`SaveChanges` (one transaction), and the row version makes a losing concurrent save roll back
entirely — so no duplicate Update/Publish outbox rows and no half-saved records.

## 3. Goals, non-goals, anti-goals

**Goals**
- No user action on the entry screen, in any order or timing, produces a duplicate record or a
  false "changed by another user".
- A background sync never invalidates the version a cataloguer is holding.
- The database itself refuses a second active record claiming the same scan.
- Only one publishing round runs at a time across all app instances.
- Every fix is covered by a test that runs the race for real.

**Non-goals**
- Anything about Omeka S behaviour, throughput, or idempotency on its side.
- Real-time collaboration (two people editing the same record and seeing each other's changes).
  Genuine cross-user conflicts keep today's "changed by another user" message.
- The stress test itself — next piece of work.

**Anti-goals (would count as failure even if the races are gone)**
- Typing in the form blocked or laggy while a save runs.
- Losing what the cataloguer typed during a save (the reason the screen stopped re-reading the
  record — see the comments in `SaveCoreAsync`/`EnsureDocumentPersistedAsync`).
- Deleting a record no longer freeing its scans for reuse (today's deliberate behaviour, see
  `FindDocumentIdsByFilePathsAsync`).

## 4. Decided

### 4.1 One operation at a time per entry screen (fixes 1, 2a, and 4 for the single-screen case)

Every database mutation the entry screen makes — autosave, Save, Save & New, Publish, attach,
remove file, reorder — runs one at a time through a single per-component gate. Whichever
operation goes first on a new record performs the insert; the ones queued behind it find
`Id != 0` and carry on with the update. Save, Publish, attach, remove and reorder buttons are
disabled while an operation is running; the form fields stay editable.

### 4.2 Publishing status moves to its own table (fixes 2b) — chosen over "retry on conflict"

`ExternalItemId`, `SyncState`, `LastSyncedPayloadHash` and `LastSyncedAt` leave the
`Documents` row for a 1:1 table keyed by the document. The worker only ever writes that
table, so it never changes `Documents.RowVersion`. The cheaper alternative — keep the columns
and have the screen silently retry when only sync fields changed — was rejected because it
leaves a race.

### 4.3 The database enforces one active claim per scan (fixes 3)

A unique index guarantees that within a project a scan path is attached to at most one
non-deleted record. Soft-deleting a record releases its scans (a flag on `DocumentFile`, set
in the same save as the soft delete) so the index can exclude them — preserving today's
"deleting frees the scans" behaviour. When the insert loses the race, the screen treats it
exactly like the existing "already used elsewhere" case: skip the file and include it in the
`FilesAlreadyUsedToast` count — no error page.

### 4.4 One publishing round at a time (fixes 5)

Each outbox tick first takes an exclusive SQL Server application lock. If another instance
holds it, the tick is skipped (not queued) and the next tick tries again.

### 4.5 The worker never records a stale push as synced (fixes 6), and ingest doesn't block re-syncs (fixes 7)

Both fixed on this branch.

- **6:** the worker notes the record's `Documents.RowVersion` when it builds the snapshot. At
  write-back, if the version has moved, it does not record `Synced`: the record stays
  Pending and a fresh `Update` row is queued, so the next tick pushes the edit. The external
  item id the push returned is still recorded — the item exists on the target either way.
  This check must not reintroduce problem 2b: the cataloguer's save never checks anything the
  worker writes.
- **7:** the "already queued" check for metadata re-syncs only counts Pending `Publish`/`Update`
  rows, not `IngestMedia` rows.

### 4.6 Tests

Every fix gets a test that actually runs the race in parallel. Data-layer fixes run in
`DocPro.Data.IntegrationTests` against the real SQL Server container (`SqlServerFixture`).

## 5. Builder's calls (made during design — review them)

- **Mapping for 4.2.** Recommended: an EF owned type (e.g. `Document.Sync`) mapped with
  `ToTable(...)` to its own table, so the aggregate's API and rules (`Document.cs:131`,
  `AcceptSaved`, `MarkSync*`, `RecordSyncOutcome`) change as little as possible. **Hard
  requirement whatever the mapping:** a test proves that a worker sync outcome leaves
  `Documents.RowVersion` unchanged, and that a cataloguer save holding the pre-sync version
  then succeeds. If EF turns out to include the owner's row or token in the update, use a
  plain 1:1 entity instead.
- **The sync table is not temporal.** The outbox already records every push; history of the
  record's own content stays on the temporal `Documents` table.
- **The index in 4.3 cannot sit on `RelativePath` directly**: it is `nvarchar(1000)` (up to
  2000 bytes) and SQL Server caps nonclustered index keys at 1700 bytes. Index a persisted
  computed hash of the path (e.g. `HASHBYTES('SHA2_256', RelativePath)`) together with
  `ProjectId`, filtered on not-released. `StorageProvider` is not part of the key: the path is
  relative to the project's one configured storage.
- **Existing duplicates:** none expected (development only). If a dev database has one, the
  migration fails with SQL Server's duplicate-key error and that database is reset. No
  clean-up step.
- **Data migration for 4.2:** the migration copies the four columns into the new table for
  every existing document (including soft-deleted ones), then drops them from `Documents`.
- **The gate in 4.1** is a small class of its own in `DocPro.Web` (there are no bUnit tests in
  the repo today), unit-tested for ordering and for "a second caller waits, never runs
  alongside". The end-to-end proof that the double insert is gone is the stress test.
- **Autosaves queued behind a running operation still run** — each saves whatever is on screen
  at that point; an extra no-op save is harmless. They are not dropped, because dropping one
  could leave typed changes unsaved.
- **Scan order across two screens on one record (4)** is left alone: rare, and the worst case
  is a tie in display order. No unique index on `(DocumentId, SortOrder)` — reorder rewrites
  every row and would trip it mid-update.
- **App lock (4.4):** session-owned lock on a connection held open for the tick, zero wait
  timeout. A transaction-owned lock is unsuitable because a tick spans several `SaveChanges`
  calls and network calls to the target. `ReconciliationWorker` gets the same treatment if it
  writes to the database; leave it alone if it only reads.
- **The gate wraps each database operation, not a whole user action**, and is not re-entrant
  by design: `PublishAsync` calls `SaveCoreAsync`, so the gate goes around the service calls,
  not around handlers that call each other. The FTPS signature check during attach runs
  outside the gate so it doesn't hold autosaves up.
- **An autosave belongs to the record it was scheduled for.** Save & New, Publish & New and
  loading another record into the component cancel the pending autosave timer (today
  `StartNewAsync` doesn't, so a stale timer can save the fresh blank draft). An autosave
  that finds a different record on screen does nothing.
- **The migration for 4.3 marks scans of already soft-deleted records as released** before
  creating the index — otherwise any dev database that reused a deleted record's scan
  (intended behaviour) would fail it.
- **Path comparison in the index matches the existing "already used" check** (which compares
  case-insensitively under the default collation): hash a normalised form of the path, e.g.
  `HASHBYTES('SHA2_256', UPPER(RelativePath))`.
- **`ReconciliationWorker` writes run rows, so it gets an app lock too** — a separate lock
  name from the publisher's.
- **Duplicate IngestMedia rows from two concurrent attaches** are tolerated: the worker works
  from per-file `IngestState`, so a second row finds nothing to do. Gate 4.1 removes the
  single-screen case anyway.

## 6. Left to the builder

- Names of the new table, flag, computed column and gate class.
- How readers of the moved fields get them (list joins, reconciliation, sync administration,
  category service, settings guard, schema-import report) — every current reader in
  `src/` must keep working; `grep -rn "SyncState\|ExternalItemId\|LastSynced" src` lists them.
- Exact UI treatment of disabled buttons (a busy indicator is welcome but not required).
- Test structure within the existing projects' conventions.

## 7. Done when

- Problems 1–5 and 7 have a test that fails on `main` and passes on the branch; problem 6 has
  a test that fails with 4.2 applied but 4.5 not, and passes with both.
- Existing test suites stay green.
- The migration applies cleanly to an empty database and to the current dev database.
- The stress test (next piece of work) can start from this branch.
