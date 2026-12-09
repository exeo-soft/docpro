# Concurrency Stress Test Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run a one-time, 10-user Playwright stress test against the running DocPro app and report whether any save failed and whether the database stayed consistent.

**Architecture:** Throwaway Node scripts in a git-ignored scratch folder. Playwright itself generates the test images (HTML rendered to JPEG/PNG/PDF), so there are no new dependencies. A small harness library drives the entry screen per user and classifies every action's outcome. A checker script drains the outbox, then runs the §6.3 SQL checks through `docker exec sqlcmd`. Phases 0–2 are separate scripts run one after another; the last task writes the report.

**Tech Stack:** Node 24 (ES modules), `playwright-core` ^1.63 (Chromium headless shell, already installed for the `run-docpro-web` skill), SQL Server 2022 container (`sqlcmd` inside it), Git Bash.

**Spec:** `docs/superpowers/specs/2026-10-20-concurrency-stress-test-design.md`

## Global Constraints

- Everything lives in `.superpowers/stress-test/` with a `.gitignore` containing `*`. Generated images go in `.superpowers/stress-test/out/` (data), separate from the scripts. No task commits anything; the report stays in the scratch folder and is summarised in chat.
- Never stage the user's pre-existing modified files (`docs/superpowers/plans/2026-10-05-multi-project.md`, `docs/superpowers/specs/2026-10-05-multi-project-design.md`, `src/DocPro.Core/NaturalStringComparer.cs`).
- The app is the user's running Aspire instance: `BASE_URL=https://localhost:7000` (`ignoreHTTPSErrors: true`). Never start, stop or rebuild it.
- Database access: `MSYS_NO_PATHCONV=1 docker exec -e SQLCMDPASSWORD="$PW" sqlserver-329ddd4b /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d docpro …` with `PW=$(dotnet user-secrets list --project src/DocPro.AppHost | sed -n 's/^Parameters:sqlserver-password = //p')`. Read-only, apart from nothing. Never print the password.
- Admin login: `PW_USER`/`PW_PASS` from `dotnet user-secrets list --project src/DocPro.Web` (`Seed:AdminEmail`, `Seed:AdminPassword`). Reuse the login and culture code from `src/DocPro.Web/.claude/skills/run-docpro-web/driver.mjs` (copy it, don't modify the skill). UI culture `el-GR`.
- Project slug `test`; entry screen `/p/test/documents/new` and `/p/test/documents/{id}`; users admin `/admin/users`.
- Test users: `stress01@stress.local` … `stress10@stress.local`, display name `Stress 01` … `Stress 10`, role `Cataloguer`, project `test`, one shared password generated once and kept in `.superpowers/stress-test/users.json`.
- Image layout: `stress-test/u01` … `u10` with 15 files each, plus `stress-test/shared` with 50 files. Two PNGs named `.jpg` sit in `u07`. About 200 files in total. Formats: mostly `.jpg`, some `.png`, a handful of `.pdf`. Sizes from tens of KB to a few MB. Some names contain Greek letters, spaces or capitals. Each image shows readable text such as `STRESS · u03 · 007`.
- Record titles: `STRESS-<run>-P<phase>-uNN-###`, where `<run>` is a UTC timestamp `yyyyMMddHHmm` fixed per phase run.
- Outcome classes: `ok`, `expected`, `failure`, exactly as defined in spec §6.1. Expected toasts are matched on the localized resource text, read from `src/DocPro.Web/Resources/**/*.el*.resx`: `FilesAlreadyUsedToast`, `FilesInvalidSignatureToast`, and the conflict message `Η καταχώρηση άλλαξε από άλλον χρήστη` (only expected in phase 2's same-record round).
- Failure signals: `#blazor-error-ui` visible; Blazor reconnect modal visible (`#components-reconnect-modal`, or the `components-reconnect-show` class); navigation to an error page; a save that hasn't settled within 30 s; any error text the screen shows that isn't on the expected list.

## Review Focus

- **The app is already in a bad state before the run** (leftover `STRESS-%` records, an open Blazor error, the user's own session holding circuits) and leftovers get counted as test results. Pinned in Task 4 Step 2: the checker scopes every check to the run id.
- **A Blazor-heavy page reports "saved" before the save actually finished.** Toasts and autosave labels can lag. Pinned in Task 3 Step 1: `waitForSettled` waits for the gate (enabled Save button) and the autosave label, not just a toast.
- **The outbox never drains** because Omeka is slow or failing, and the checks run on a half-finished state. Pinned in Task 4 Step 3: the drain waits up to 10 min and reports pending rows instead of silently continuing.
- **A deadlock dismissed as load noise** — any 1205 in the app log or a lost circuit is a failure; pinned in Task 3 Step 3.
- **Parallel browsers starve the machine** and timeouts look like app failures. Pinned in Task 6 Step 2: the phase 1 script records CPU and timeout counts; if more than 5% of actions time out, the report flags the run as inconclusive instead of failed.

---

### Task 1: Scratch workspace and test images

**Files:**
- Create: `.superpowers/stress-test/.gitignore` (`*`)
- Create: `.superpowers/stress-test/package.json` (`"type": "module"`, dependency `playwright-core` `^1.63.0`)
- Create: `.superpowers/stress-test/make-images.mjs`
- Create: `.superpowers/stress-test/verify-images.mjs`
- Output: `.superpowers/stress-test/out/stress-test/**`, `.superpowers/stress-test/out/manifest.csv`

**Interfaces:**
- Produces: the folder `out/stress-test/` (layout per Global Constraints), and `out/manifest.csv` with columns `folder,file,format,bytes,mislabelled`. Later tasks read the manifest to know which files each user owns.

- [ ] **Step 1: Write `verify-images.mjs`** (it plays the role of the test). It reads the manifest and checks:
  - 10 `uNN` folders × 15 files, plus `shared` × 50;
  - every file's first bytes match its real format (JPEG `FF D8 FF`, PNG `89 50 4E 47 0D 0A 1A 0A`, PDF `%PDF-`);
  - exactly 2 files are mislabelled, both in `u07`, both PNG bytes behind a `.jpg` name;
  - at least one file is ≥ 2 MB and at least one is ≤ 100 KB;
  - at least 5 names contain Greek letters and at least 5 contain spaces.

  It prints `OK <n> files` or lists each violation and exits 1.

- [ ] **Step 2: Run it to verify it fails**

Run: `cd .superpowers/stress-test && npm install --no-audit --no-fund && node verify-images.mjs`
Expected: exits 1 (manifest missing).

- [ ] **Step 3: Implement `make-images.mjs`.** Open one Chromium page. For each file, set the page content to a sized HTML card showing the label (`STRESS · u03 · 007` or `STRESS · shared · 031`). Capture it with `page.screenshot({ type: 'jpeg' | 'png' })` or `page.pdf()`. Vary the viewport and add a noise or gradient background to reach the size spread. Use a fixed random seed. Write the manifest. Re-running replaces `out/`.

- [ ] **Step 4: Run both scripts**

Run: `node make-images.mjs && node verify-images.mjs`
Expected: `OK 200 files` (or the exact total the script chose, between 190 and 210).

- [ ] **Step 5: Hand over to the user.** Report the absolute path of `out/stress-test/` and ask them to drop the whole `stress-test` folder into `Dotsoft_EXEO/` on the project's storage server (SFTP `62.103.119.167:55576`). No commit.

---

### Task 2: Test users and upload check

**Files:**
- Create: `.superpowers/stress-test/lib/session.mjs`
- Create: `.superpowers/stress-test/setup-users.mjs`
- Create: `.superpowers/stress-test/check-upload.mjs`
- Output: `.superpowers/stress-test/users.json`

**Interfaces:**
- Produces:
  - `lib/session.mjs`: `export async function openSession(browser, { email, password, culture = 'el-GR' }): Promise<{ context, page }>`. Logs in and throws if still on `/Account/Login`.
  - `export const BASE_URL`.
  - `export async function adminCredentials(): Promise<{ email, password }>` (reads the env vars).
  - `users.json`: `{ password, users: [{ email, displayName }] }`.

- [ ] **Step 1: Implement `setup-users.mjs`.** Log in as admin and open `/admin/users`. For each of the 10 users, skip it if its email is already in the grid. Otherwise: New user → Email → Display name → Role `Cataloguer` → Projects `test` → Password → Save. Then reload and check that all 10 rows show role Cataloguer and project `test`.

- [ ] **Step 2: Run it twice**

Run: `node setup-users.mjs && node setup-users.mjs`
Expected: the first run prints `created 10`, the second prints `created 0, existing 10`. Then run:

`… sqlcmd … -Q "SELECT COUNT(*) FROM AspNetUsers WHERE Email LIKE 'stress%@stress.local'; SELECT COUNT(*) FROM ProjectMembers pm JOIN AspNetUsers u ON u.Id=pm.UserId WHERE u.Email LIKE 'stress%@stress.local'"`

Expected: `10` and `10`.

- [ ] **Step 3: Implement `check-upload.mjs`.** As `stress01`, open `/p/test/documents/new` and open the file picker. Navigate to `stress-test`, then into each sub-folder. Count the listed supported files and compare against the manifest. The two mislabelled files still list, because they carry a `.jpg` name. Print a per-folder table, and exit 1 on any mismatch.

- [ ] **Step 4: Run it (after the user confirms the upload)**

Run: `node check-upload.mjs`
Expected: every folder matches the manifest count. If the folder is missing, stop and ask the user. No commit.

---

### Task 3: Entry-screen harness and outcome classifier

**Files:**
- Create: `.superpowers/stress-test/lib/entry.mjs`
- Create: `.superpowers/stress-test/lib/observe.mjs`
- Create: `.superpowers/stress-test/lib/rng.mjs`
- Create: `.superpowers/stress-test/selftest.mjs`

**Interfaces:**
- Consumes: `openSession`, `BASE_URL` (Task 2).
- Produces (`lib/entry.mjs`, all methods `async`, all take the user's `page`):
  - `newRecord(page)`
  - `typeTitle(page, title)`
  - `fillRequired(page)`: picks the only category and document type, sets today's date wherever the form requires one, and fills any required admin-defined field with `STRESS`.
  - `attach(page, folder, fileNames, { waitForFinish = true })`
  - `save(page)`
  - `pressCtrlS(page, times)`
  - `publish(page)`
  - `saveAndNew(page)`
  - `publishAndNew(page)`
  - `openRecord(page, id)`
  - `currentRecordId(page): number | null` (read from the URL)
  - `removeScan(page, index)`
  - `moveScan(page, index, 'up' | 'down')`
  - `waitForSettled(page, { timeoutMs = 30000 })`: settled means the Save button is enabled again and the autosave label no longer says unsaved.
- Produces (`lib/observe.mjs`):
  - `createLog(path)` returns `{ write(entry) }`, appending one JSON line per entry with fields `{ ts, run, phase, user, recordTitle, recordId, action, outcome, detail, ms, screenshot }`.
  - `async function act(ctx, action, fn)`: runs `fn`, times it, classifies the outcome, takes a screenshot on `failure`, writes the line, and never throws.
  - `classify(signals): 'ok' | 'expected' | 'failure'`, a pure function over `{ blazorError, reconnect, errorPage, timedOut, toasts: string[], errorText, phase, scenario }`.
- Produces (`lib/rng.mjs`): `seeded(seed): () => number` (mulberry32).

- [ ] **Step 1: Write `selftest.mjs`.** A plain Node assert script with no browser. It feeds `classify` these cases and asserts each result:
  - `{}` → `ok`
  - `{ toasts: [FilesAlreadyUsedToast text], phase: 2 }` → `expected`
  - `{ toasts: [FilesAlreadyUsedToast text], phase: 1 }` → `failure` (in phase 1 every user owns its own folder)
  - `{ errorText: 'Η καταχώρηση άλλαξε από άλλον χρήστη…', phase: 2, scenario: 'same-record' }` → `expected`
  - `{ errorText: 'Η καταχώρηση άλλαξε από άλλον χρήστη…', phase: 1 }` → `failure`
  - `{ toasts: [FilesInvalidSignatureToast text] }` → `expected`
  - `{ reconnect: true, phase: 2, scenario: 'same-record' }` → `failure`
  - `{ reconnect: true, phase: 1 }` → `failure`
  - `{ blazorError: true }` → `failure`
  - `{ timedOut: true }` → `failure`
  - `{ errorText: 'something unexpected' }` → `failure`
  - and `seeded(42)` produces the same first 3 numbers on two calls.

  Toast texts are loaded from the `.resx` files, not hard-coded.

- [ ] **Step 2: Run it to verify it fails**

Run: `node selftest.mjs`
Expected: fails (modules missing).

- [ ] **Step 3: Implement `observe.mjs` and `rng.mjs`**, then `entry.mjs`. Selectors are the builder's call: prefer `aria-label`/`title` attributes, which the entry screen buttons carry, and the field anchors (`id` from `BasicFieldAnchor`). `act` must catch everything, including a dead page.

- [ ] **Step 4: Run the self-test and a one-record live check**

Run: `node selftest.mjs`
Expected: `selftest OK`.

Then run a 10-line throwaway snippet (not kept) as `stress01`: `newRecord`, `typeTitle('STRESS-HARNESS-CHECK')`, `fillRequired`, `attach('stress-test/u01', [first file])`, `save`.
Expected: logged `ok`, and the DB shows exactly one live record with that title and one file. Leave the record; the checker ignores titles without a run id. No commit.

---

### Task 4: Drain, database checks, log scan

**Files:**
- Create: `.superpowers/stress-test/lib/db.mjs`
- Create: `.superpowers/stress-test/checks.sql`
- Create: `.superpowers/stress-test/check-db.mjs`

**Interfaces:**
- Produces:
  - `lib/db.mjs`: `export async function query(sql): Promise<string[][]>`. Runs `sqlcmd` through `docker exec` with `-h -1 -W -s "|"`, and the password stays in the child environment only.
  - `check-db.mjs --run <run> [--log <jsonl>...] [--drain]`: prints one line per check as `PASS <name>` or `FAIL <name>` followed by the offending rows, and writes `checks-<run>.json`.

- [ ] **Step 1: Write `checks.sql`.** One named query per spec §6.3 check, each scoped to `Title LIKE 'STRESS-<run>-%'` (or to paths under `stress-test/`). Each returns only offending rows:
  1. `duplicate-records`
  2. (`nothing-lost` is done in JS: every `recordId`/title the logs report saved must exist with its title)
  3. `one-owner-per-image`
  4. `shared-attached-once`: every `shared/` path attached exactly once among non-released rows. The JS part compares the number of "already used" skips in the logs with the losing attempts.
  5. `outbox-pending-dupes` and `outbox-left-pending`; `outbox-failed` lists rows and errors as info
  6. `synced-with-pending-update`; `published-not-synced`
  7. `sync-row-missing-or-extra`
  8. `sortorder-duplicates`
  9. `mislabelled-attached`

- [ ] **Step 2: Implement `check-db.mjs`.** With `--drain`, poll `SELECT COUNT(*) FROM SyncOutboxes WHERE State = <Pending> AND NextAttemptAt <= SYSUTCDATETIME()` every 10 s for up to 10 min. Look up the enum value in `SyncOutboxState`. Log progress, and on timeout continue but mark the run `drain-timeout`. Then run every check.

- [ ] **Step 3: Verify against the harness-check record**

Run: `node check-db.mjs --run HARNESS --drain`
Expected: every check `PASS` (nothing is in scope for that run id). Then feed it a fake log
line claiming a saved record `STRESS-HARNESS-P0-u01-999` that doesn't exist:
`node check-db.mjs --run HARNESS --log fake.jsonl`
Expected: `FAIL nothing-lost` naming that title.

- [ ] **Step 4: Log scan.** Add `--app-log <file>` support: count lines matching `deadlock|1205|Unhandled exception|Outbox tick failed|threw while being processed|Exception`. The builder tries to obtain the web resource's console log from the Aspire dashboard (the dashboard API key is in the AppHost user-secrets). If that isn't possible, ask the user to export it from the dashboard after each phase. Without a log, the report says §6.2 was not checked. No commit.

---

### Task 5: Phase 0 — one browser, the stop gate

**Files:**
- Create: `.superpowers/stress-test/phase0.mjs`
- Output: `.superpowers/stress-test/runs/<run>/phase0.jsonl`, screenshots

**Interfaces:**
- Consumes: `openSession` (Task 2), `entry`/`observe` (Task 3), `check-db.mjs` (Task 4).

- [ ] **Step 1: Implement `phase0.mjs`** as `stress01`, with the three spec §5.1 scenarios:
  - (a) `typeTitle` then immediately `attach` 3 files from `u01` (no wait);
  - (b) on a new record, type while calling `pressCtrlS(page, 6)` interleaved;
  - (c) `attach` 10 files from `u02` with `waitForFinish: false`, then `saveAndNew` at once.

  After (c), assert that the abandoned record holds only the files attached before Save & New, and that the fresh blank record holds none.

- [ ] **Step 2: Run phase 0 and check the database**

Run: `node phase0.mjs && node check-db.mjs --run <run> --log runs/<run>/phase0.jsonl --drain`
Expected: every logged action is `ok`, every check `PASS`, and exactly 3 records for the run (no duplicates). **If anything fails: stop the plan and report** (spec §5.1).

---

### Task 6: Phase 1 — 10 users, own folders

**Files:**
- Create: `.superpowers/stress-test/phase1.mjs`
- Output: `runs/<run>/phase1.jsonl`, `runs/<run>/phase1-meta.json`

- [ ] **Step 1: Implement `phase1.mjs`.** One browser, 10 contexts, one per user, all started together. Each user loops for `--minutes 12` (default) over its own `uNN` files, following spec §5.2, using `seeded(<run seed> + userIndex)`:
  - attach 1–3 files, 40% of the time inside the autosave window;
  - save by button or `pressCtrlS(3..6)`;
  - publish every 2nd record, alternating `saveAndNew`/`publishAndNew`, with every 6th record doing `saveAndNew` mid-attach;
  - every 5th published record: `openRecord` again after a delay drawn from {2, 5, 10, 15} s, edit the title suffix, and save;
  - every 7th record `removeScan` or `moveScan`.

  When a user's files run out, it keeps creating records without attaching. The seed goes in `phase1-meta.json`.

- [ ] **Step 2: Record machine load.** Sample OS CPU every 5 s into `phase1-meta.json`, and count timeouts. If timeouts exceed 5% of actions, mark the meta `inconclusive: machine-bound`.

- [ ] **Step 3: Run phase 1 and check**

Run: `node phase1.mjs --minutes 12 && node check-db.mjs --run <run> --log runs/<run>/phase1.jsonl --drain [--app-log <file>]`
Expected: zero `failure` lines and every check `PASS`. Record the counts either way. A failure doesn't stop phase 2; the report covers both.

---

### Task 7: Phase 2 — 3 users on one folder, and a same-record conflict

**Files:**
- Create: `.superpowers/stress-test/lib/barrier.mjs` (`createBarrier(n): { wait(): Promise<void> }`, in-process)
- Create: `.superpowers/stress-test/phase2.mjs`
- Output: `runs/<run>/phase2.jsonl`

- [ ] **Step 1: Implement `phase2.mjs`.**
  - **Round A ("same images, same moment").** Users `stress01`–`03` each start a new record (title + required fields), then hit the barrier, then `attach` the same next 5 `shared` files in the same order. Repeat until all 50 are used (10 rounds). Each lost file must show up in that user's `FilesAlreadyUsedToast` count, logged as `expected`.
  - **Round B ("same record, two people").** `stress04` creates and saves a record. `stress04` and `stress05` both `openRecord` it, both edit the title, and both save after a barrier. Expect one `ok` and one `expected` conflict (scenario `same-record`). Run 3 such rounds.
  - **Round C.** One extra round where `stress04` publishes while `stress05` attaches a `shared` file. There are none left, so attach `u10`'s last file. Both start at a barrier.

- [ ] **Step 2: Run phase 2 and check**

Run: `node phase2.mjs && node check-db.mjs --run <run> --log runs/<run>/phase2.jsonl --drain [--app-log <file>]`
Expected:
- `shared-attached-once` PASS;
- the skip count equals the losing attempts;
- Round B: exactly one conflict per round;
- Round C is `ok` or `expected`, never `failure`;
- all other checks PASS.

---

### Task 8: Report

**Files:**
- Create: `.superpowers/stress-test/report.mjs`
- Output: `.superpowers/stress-test/runs/REPORT.md`

- [ ] **Step 1: Implement `report.mjs`.** It reads every phase's `.jsonl`, `checks-*.json` and `*-meta.json` and writes the spec §8 sections:
  - per phase: users, duration, records, saves, publishes, attaches attempted and succeeded;
  - outcome counts by class;
  - every failure with screenshot path and log excerpt;
  - log findings;
  - each check as PASS or with its rows;
  - the verdict line (`PASS`, `FAIL`, or `INCONCLUSIVE`);
  - reproduction seeds;
  - leftovers: record count, Omeka item ids from `DocumentSyncStatuses.ExternalItemId` for the run's records, the SFTP folder, and how to restore the DB backup.

- [ ] **Step 2: Generate and read it**

Run: `node report.mjs && cat runs/REPORT.md`
Expected: all sections present and numbers consistent with the logs. Summarise the verdict and the key numbers to the user in chat. No commit. The scratch folder stays until the user says otherwise.
