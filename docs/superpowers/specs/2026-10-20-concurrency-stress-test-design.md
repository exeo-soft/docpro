# Concurrency stress test — design

**Date:** 2026-10-20
**Branch:** `fix/concurrent-save-safety`
**Status:** Approved

## 1. Why

The branch fixes seven concurrency problems in cataloguing (see
`2026-10-20-concurrent-save-safety-design.md`). The automated tests prove each race in
isolation; this is a **one-time** run that shows how the real app behaves when several people
catalogue at once, through real browsers, against the real demo setup (Aspire SQL Server
container, SFTP storage, demo Omeka S). It is a process, not a tool: the scripts are
throwaway and nothing of them is kept in the repo. The deliverable is the answer —
a report that says whether saving ever failed and whether the database stayed consistent.

## 2. Goals, non-goals, anti-goals

**Goals**
- Under 10 simultaneous users, **no save fails**: no error page, no Blazor error bar, no lost
  circuit, no "Η καταχώρηση άλλαξε από άλλον χρήστη" where nobody else touched the record.
- With 2–3 users working through **the same folder** at once, the database lock holds: every
  image ends up on exactly one record, the losers get the "already used" warning, nothing is
  half-saved.
- After the run, **the database is consistent** (checks in §6).

**Non-goals**
- Omeka S performance or correctness. Publishing stays on (the user's decision: it is a demo
  instance), so the publisher's database paths are exercised, but what Omeka does with the
  items is not judged.
- Benchmarking. Timings are recorded for context only.
- A reusable tool, CI job or anything committed besides this document and the final report.

**Anti-goals**
- Counting the conflicts the test provokes on purpose (§5.3) as failures, or hiding real
  failures among them. The report keeps the two apart.
- Leaving the demo database in a state that can't be reset.

## 3. Environment (as it is today)

- App: `DocPro.AppHost` (Aspire) running from this checkout on `fix/concurrent-save-safety`;
  web on `https://localhost:7000` (`:5157` redirects there).
- Database: `docpro` in the persistent Aspire SQL Server container (`sqlserver-…`,
  `127.0.0.1:18366`; `sa` password in the AppHost user-secrets `Parameters:sqlserver-password`).
  All migrations applied; 1 project (`test`), 0 records, 1 user (the seeded admin), no project
  members yet. The project already has what a record needs: 1 category, 1 document type and
  form templates (one Published, imported from Omeka), so no taxonomy setup is required.
  Roles: `Administrator`, `Cataloguer`.
  A backup exists in the container: `/var/opt/mssql/data/docpro-2026-10-20-after-migrations.bak`.
- Storage for project `test`: SFTP `62.103.119.167:55576`, user `Dotsoft-Exeo`, root
  `Dotsoft_EXEO` (password and host-key fingerprint in the project's settings).
- Publishing for project `test`: Omeka S at `https://kontogeorgis-admin.repository.gr/`,
  enabled, publish-as-public on. Left as is.
- Accepted scan types: `.jpg/.jpeg/.png/.pdf`; the app checks the first bytes match the
  extension.
- Per-user limit of 10 open circuits (`OpenCircuits.PerUserLimit`).
- Existing Playwright driver with working login/culture handling:
  `src/DocPro.Web/.claude/skills/run-docpro-web/driver.mjs` (Node 24, playwright-core installed).

## 4. Setup

### 4.1 Test images — generated, not downloaded

About **200 files** generated locally, each a real, valid file with readable text on it
(e.g. "STRESS · u03 · 007") so it's recognisable in the viewer:
- mostly JPEG, some PNG, a handful of small PDFs;
- sizes from tens of KB to a few MB;
- some names with Greek letters, spaces and capitals;
- **two deliberately mislabelled files** (a PNG named `.jpg`) in one user folder, to confirm the
  signature check still refuses them under load.

Folder layout on the SFTP storage, under `Dotsoft_EXEO/stress-test/`:
- `u01/` … `u10/` — 15 files each (phase 1, one folder per user);
- `shared/` — 50 files (phase 2).

### 4.2 Upload — done by the user

The app stores the SFTP password encrypted and never reads it back, so the builder does not
upload. The builder prepares the complete `stress-test/` folder locally (layout above, plus a
manifest listing every file with its size and the folder it belongs to) and hands it to the
user, who drops it under `Dotsoft_EXEO/` on the project's storage server. Before phase 0 the
builder verifies the upload **through the app** (the entry screen's file picker, as the
admin): every folder present with the expected file count. Nothing outside `stress-test/` is
touched.

### 4.3 Test users

Ten users `stress01` … `stress10`, members of project `test` with the `Cataloguer` role, created **through the app's own admin screens** by Playwright as the seeded
admin (so creation goes through the real code path). One user per browser keeps each well
under the 10-circuit limit.

### 4.4 Where the scripts live

A scratch folder that git ignores (`.superpowers/stress-test/`, with its own `.gitignore`
`*`), with generated images in their own sub-folder separate from the scripts. Copy the
driver's login/culture code rather than modifying the skill.

## 5. The run

### 5.1 Phase 0 — one browser, smoke + the deferred manual check

One user, before any load. Doubles as Task 5 Step 6 of the fix plan:
(a) type a title and attach 3 images within the 2-second autosave window;
(b) on another new record, press Ctrl+S repeatedly while typing;
(c) start attaching 10 images and press Save & New while it runs.
If phase 0 fails, stop and report — the load phases would only repeat the failure.

### 5.2 Phase 1 — 10 users, each on their own folder

Ten browser contexts in parallel, one per user, each working only through its own `uNN/`
folder for roughly 10–15 minutes. Each user loops over "a record":
- open a new record, type a unique title `STRESS-<run>-P1-uNN-###`, fill the required fields
  (classification, document type, dates as the form asks);
- attach 1–3 images from its folder, sometimes **within the autosave window** (double-insert
  race), sometimes after it;
- save by button, sometimes by **Ctrl+S pressed several times**;
- **publish every second record**; use **Save & New** for some and **Publish & New** for
  others; on some records press Save & New **while an attach is still running**;
- about every fifth record, come back after publishing and **edit it again**, with the delay
  varied (about 2 s, 5 s, 10 s, 15 s) so some edits land while the publisher is mid-push and
  some after its write-back — the old false-conflict and stale-sync paths;
- occasionally remove or reorder a scan.
Randomised but seeded, so a failing sequence can be re-run.

### 5.3 Phase 2 — 2–3 users on the same folder (the lock)

After phase 1 finishes:
- **Same images, same moment:** three users, each on its own new record, attach the same
  `shared/` images in the same order, started together (a barrier so the attaches really
  overlap). Repeat in rounds until `shared/` is used up. Expected: each image on exactly one
  record; the others skipped with the "already used" toast (`FilesAlreadyUsedToast`).
- **Same record, two people:** two users open the same existing record and both edit and save.
  Expected: one save wins, the other gets "Η καταχώρηση άλλαξε από άλλον χρήστη" — this is a
  correct, *expected* conflict and is reported as such. Include one round where one user
  publishes while the other attaches a scan.

### 5.4 Drain

After the last browser action, wait until the publisher has no due Pending outbox rows (it
ticks every 10 s; cap the wait at about 10 minutes), then run the checks.

## 6. What is checked

### 6.1 In the browser (every action, every user)

One log line per action: time, user, phase, record title/id, action, outcome, duration.
Outcomes classified as:
- **ok**;
- **expected** — "already used" toast in phase 2; the "changed by another user" message in
  the deliberate same-record scenario; the mislabelled-file warning;
- **failure** — anything else: any SQL 1205 deadlock, Blazor error bar, error page, lost
  circuit/reconnect overlay, "changed by another user" outside the deliberate scenario, a save
  that never completes, a toast or message that isn't one of the expected ones.
A screenshot is taken on every failure.

### 6.2 In the app's logs

The app's console/Aspire logs for the run window, scanned for exceptions, SQL errors (in
particular deadlock 1205) and worker "tick failed" / "row threw" entries.

### 6.3 In the database (after the drain)

Each check lists the offending rows, not just a count:
1. **No duplicate records:** no `STRESS-%` title appears on more than one live record.
2. **Nothing lost:** every record the browser log reports as saved exists, with the title (and
   the fields) that were typed.
3. **One owner per image:** no `RelativePath` under `stress-test/` has more than one
   non-released `DocumentFiles` row.
4. **Phase 2 adds up:** every `shared/` image attached exactly once; the number of "already
   used" skips the browsers saw matches the attempts that lost.
5. **Outbox sane:** at most one Pending `Publish`/`Update` row per record at any point we can
   see; after the drain none Pending; every `Failed` row listed with its error.
6. **Sync status honest:** no record says `Synced` while it has a Pending `Update` row; every
   published record ends `Synced` (or `Failed`, with the outbox error as the reason).
7. **Sync table complete:** every `Documents` row has exactly one `DocumentSyncStatuses` row.
8. **Scan order sane:** no two scans of one record share a `SortOrder`.
9. **Rejected files stayed out:** neither mislabelled file is attached anywhere.

## 7. Pass / fail

**Pass** = zero browser failures (§6.1), no deadlocks or unhandled exceptions in the logs
(§6.2), and zero violations in §6.3. Expected outcomes are counted and shown, never mixed in.

The `PublishAsync` deadlock once carved out here was fixed before the run
(`docs/superpowers/plans/2026-10-21-lock-order-fixes.md`), so a deadlock is a failure like any
other.

## 8. Report

A short markdown report (kept in the scratch folder and summarised in chat):
- per phase: users, duration, records created, saves, publishes, attaches attempted/succeeded;
- browser outcomes by class, with every failure's screenshot path and log excerpt;
- log findings;
- each §6.3 check with PASS or the offending rows;
- the overall verdict, and for any failure the seed and sequence to reproduce it;
- what was left behind (records, Omeka items, SFTP files) and how to remove it.

## 9. After the run

Nothing is cleaned up automatically. The report lists what to remove; the database can be put
back with the backup in §3. The dummy items stay on the demo Omeka until someone deletes them.

## 10. Builder's calls (review them)

- Images generated locally rather than downloaded — no licensing questions, controllable sizes
  and names, guaranteed-valid file signatures.
- 200 images split 10 × 15 + 50 shared; two mislabelled files.
- Test users created through the admin UI, one user per browser.
- Phase 1 length about 10–15 minutes; phase 2 with three users.
- Phase 0 is a stop gate.
- Scripts and images live in a git-ignored scratch folder; only this document and the report
  summary come back to the user.
- No automatic clean-up afterwards.
- Re-edit delays are spread (2–15 s) instead of a fixed 15 s, since the demo Omeka's
  round-trip time isn't known.
- Setup is re-runnable: existing `stress01…10` users and already-uploaded files are reused
  rather than recreated, and every record title carries a run id
  (`STRESS-<run>-P1-uNN-###`) so a second attempt never collides with leftovers of the first.

## 11. Left to the builder

- Selectors, waits and the exact way each form field is filled.
- Whether the 10 users run as contexts in one browser process or as separate processes.
- How the barrier in phase 2 is implemented.
- Report formatting.
