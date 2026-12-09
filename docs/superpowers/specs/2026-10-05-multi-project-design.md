# Multi-project support — design

**Status:** approved in conversation 2026-10-05, awaiting written-spec review
**Branch:** `feature/multi-project` (from `security-hardening`, rebase onto `main` once that merges)

## 1. Goal

One client deployment hosts several **projects**. Each project has its own Omeka S connection
(optional), its own document storage (Local / SMB / FTPS / SFTP), its own schema and its own
records. The Administrator creates and configures projects; Cataloguers work only in the projects
they are assigned to.

### 1.1 Agreed requirements

- One client organisation, one deployment, one database — projects are collections/archives of the
  same organisation, **not** separate customers. No database-per-project, no hard isolation.
- Each project: own Omeka S connection, own storage provider and settings.
- Only the global **Administrator** creates and configures projects. Roles stay two:
  **Administrator** and **Cataloguer**. No per-project role — a user is a member of a project or not.
- The Administrator sees and can open every project without being a member.
- A Cataloguer sees only projects they are a member of.
- Work is **one project at a time**. After login the user picks a project; every screen then shows
  only that project. No cross-project lists, search or statistics.

### 1.2 Assumptions accepted with the design

1. Omeka is optional per project (D7 now applies per project).
2. Storage is required for data entry in a project.
3. Deactivation is **not** deletion — a deactivated project is hidden from the picker, skipped by
   workers, and keeps its data. An administrator can also delete a project outright, with its data,
   behind a typed confirmation.
4. A Cataloguer with exactly one project skips the picker; everyone else lands on their last-used
   project if it is still accessible.
5. Global: users, keyboard shortcuts, Data Protection / Key Vault.
6. Per project: Omeka and storage settings, schema import, categories, document types, form
   templates and fields, vocabularies, publishing mappings, basic field layout, documents and
   files, outbox, reconciliation, sync administration.
7. Membership is editable from both the project and the user.
8. `/files/{id}` and every document page check project access, not only authentication.
9. There is no Default project. An empty installation simply starts with none — the Administrator
   creates the first one. An installation that already holds catalogue data has nowhere to move it
   into, so the migration refuses to run against it.
10. Guardrails: Omeka base URL locked once documents are published; storage provider/root locked
    once files are linked; documents never move between projects.

### 1.3 Out of scope

- Project-level administrators / per-project roles (can be added later as a `Role` column on
  `ProjectMembers`).
- Cross-project views, reports or search.
- Copying/cloning configuration between projects.
- Moving documents between projects.
- Per-project secrets in Key Vault.

## 2. Decision-log impact (PLAN.md)

Add **D18 — Projects inside a deployment**: one deployment per client still holds (D1), but a
deployment contains N projects, each with its own publishing target, storage and schema. Isolation
is by `ProjectId` + EF Core named query filter + composite foreign keys, not by database.

Amend:
- **D1** — single-tenant per client, *with projects inside*.
- **D7** — publishing optional *per project*.
- **D12** — Omeka is the schema source of truth *for its project*.
- **D14** — two roles, plus project membership for Cataloguers.
- **D16** — a Cataloguer sees and edits all records *in their projects*.
- **D17** — storage provider chosen *per project*.

## 3. Data model

### 3.1 New tables

| Table | Columns | Notes |
|---|---|---|
| `Projects` | `Id` PK, `Name` nvarchar(200), `Slug` nvarchar(100) **unique**, `IsActive` bit, `CreatedAt` datetimeoffset, `CreatedBy` nvarchar(200) | `Slug` is immutable after creation (§6.1) |
| `ProjectMembers` | `ProjectId` FK, `UserId` FK → `AspNetUsers` (cascade); PK (`ProjectId`, `UserId`) | Administrators are never stored here — their access comes from the role |
| `ProjectSettings` | `ProjectId` FK, `Section` nvarchar(100), `Key` nvarchar(100); PK (`ProjectId`, `Section`, `Key`); `Value` nvarchar(max), `IsSecret` bit | Same shape and semantics as `InstanceSettings` |

`ApplicationUser` gains `LastProjectId int?` (no FK; a stale value is simply ignored).

### 3.2 Settings split

| Lives in `ProjectSettings` (per project) | Stays in `InstanceSettings` (global) |
|---|---|
| `Omeka:*` (BaseUrl, Enabled, KeyIdentity, KeyCredential, PublishAsPublic, SchemaImportedAt, SideloadEnabled, SideloadPathPrefix) | `EntryForm:Shortcuts` |
| `Storage:*` (Provider, RootPath, Ftps*, Sftp*) | |
| `EntryForm:BasicFields` | |

`ProjectSettingsService` protects secrets with the **same Data Protection purpose**
(`DocPro.InstanceSetting.v1`) as `InstanceSettingsService`. There is no Default project for an
upgrade to move existing rows into (§1.2 assumption 9), so the migration simply deletes the old
global rows of these kinds from `InstanceSettings`; each project then configures its own
`Omeka`/`Storage`/`EntryForm:BasicFields` settings in `ProjectSettings` from a clean slate.

### 3.3 `ProjectId` on every project-scoped table

`ProjectId int NOT NULL` with FK → `Projects` on:

- Roots: `Categories`, `DocumentTypes`, `FormTemplates`, `Vocabularies`, `PublishingMappings`,
  `Documents`, `ReconciliationRuns`, `ProjectSettings`.
- Children (denormalised on purpose): `SubCategories`, `FieldDefinitions`, `VocabularyTerms`,
  `DocumentFiles`, `SyncOutboxes`.

Children carry their own `ProjectId` so that queries starting from them (`/files/{id}` starts from
`DocumentFiles`, the outbox worker from `SyncOutboxes`) are filtered without joins, and so the
model rule stays uniform: *every project-scoped entity has the `"Project"` filter*.

`ProjectId` is an EF Core **shadow property** — it is not declared on the entity classes.
Five of the scoped entities (`FormTemplate`, `FieldDefinition`, `Vocabulary`, `VocabularyTerm`,
`PublishingMapping`) live in `DocPro.DynamicForms`, which may not depend on `DocPro.Data`
(engine boundary, PLAN.md §3.2), so a marker interface or base class is not available to them.
Each scoped entity's configuration calls `builder.IsProjectScoped()`, which adds the shadow
property, its FK to `Projects` (restrict) and a model annotation that the filter convention, the
stamping and the model test read. Code that needs the value reads it with
`EF.Property<int>(e, "ProjectId")` (queries) or `entry.Property("ProjectId")` (change tracker).
Nothing outside `DocProDbContext` ever writes it.

`Projects` and `ProjectMembers` are **not** project-scoped: they are administered across projects
and read by `IProjectAccess` before any project is current. `ProjectMembers` is the only entity
with a `ProjectId` that is deliberately unfiltered; the model test names it as the single
exception.

### 3.4 Cross-project consistency enforced by SQL Server

Each referenced principal (`Categories`, `SubCategories`, `DocumentTypes`, `Documents`,
`FormTemplates`, `Vocabularies`) gets an alternate key (`Id`, `ProjectId`). Foreign keys between
project-scoped tables become composite and include `ProjectId`:

| Dependent | Composite FK |
|---|---|
| `Documents` | (`CategoryId`, `ProjectId`) → `Categories`; (`SubCategoryId`, `ProjectId`) → `SubCategories`; (`DocumentTypeId`, `ProjectId`) → `DocumentTypes` |
| `SubCategories` | (`CategoryId`, `ProjectId`) → `Categories` |
| `DocumentFiles`, `SyncOutboxes` | (`DocumentId`, `ProjectId`) → `Documents` |
| `FieldDefinitions` | (`TemplateId`, `ProjectId`) → `FormTemplates`; (`VocabularyId`, `ProjectId`) → `Vocabularies` |
| `FormTemplates` | (`DocumentTypeId`, `ProjectId`) → `DocumentTypes` |
| `VocabularyTerms` | (`VocabularyId`, `ProjectId`) → `Vocabularies` |

Delete behaviours stay as today (cascade / restrict per relationship). For nullable references
(`SubCategoryId`, `VocabularyId`, `FormTemplates.DocumentTypeId`) SQL Server skips the FK check
when any column is NULL, which is the desired semantics.

`Documents.TemplateVersionId` stays a logical reference without FK (existing design);
`DocumentService` verifies the template belongs to the current project — the project filter on
`FormTemplates` makes a foreign template unresolvable, so this falls out of the existing lookup.

### 3.5 Indexes made project-aware

| Today | Becomes |
|---|---|
| `PublishingMappings(SourceKey)` unique | (`ProjectId`, `SourceKey`) unique |
| `FormTemplates(DocumentTypeId, State, Version)` | (`ProjectId`, `DocumentTypeId`, `State`, `Version`) |
| `FieldDefinitions(Key)` | (`ProjectId`, `Key`) |
| `SyncOutboxes(State, NextAttemptAt)` | (`ProjectId`, `State`, `NextAttemptAt`) |
| `ReconciliationRuns(StartedAt)` | (`ProjectId`, `StartedAt`) |

`Documents` gets an index on `ProjectId` (leading column for list/search queries); existing
search indexes get `ProjectId` prepended where they serve the document list.

### 3.6 Migration `AddProjects` (one migration)

0. First statement: if any of `Categories`, `DocumentTypes`, `FormTemplates`, `Vocabularies`,
   `PublishingMappings`, `Documents` or `ReconciliationRuns` already holds a row, `THROW` and abort.
   There is no Default project any more (§1.2 assumption 9), so an installation that has actually
   been used has nowhere to move its data into; EF runs the migration in a transaction, so the
   `THROW` rolls back everything that follows.
1. Create `Projects`, `ProjectMembers`, `ProjectSettings` (no seed row — an empty installation
   starts with no projects at all).
2. Add `ProjectId` to each table in §3.3 with a temporary default `1`, then drop the default
   constraint so new rows always receive their value from the `SaveChanges` stamping. The guard in
   step 0 guarantees every one of these tables is empty, so the default value itself is never
   actually written to a row.
3. Drop old FKs/indexes; create alternate keys, composite FKs and indexes from §3.4–3.5.
4. Delete the rows `InstanceSettings` no longer needs: `Section IN ('Omeka','Storage') OR
   (Section = 'EntryForm' AND [Key] = 'BasicFields')`. Nothing to move them into — each project
   configures its own from a clean slate.
5. Add `AspNetUsers.LastProjectId`.

`Down` reverses it for development use; production rollback is restore-from-backup, as for every
existing migration.

## 4. Isolation mechanism

### 4.1 Pieces

| Piece | Lives in | Responsibility |
|---|---|---|
| `IProjectContext` (scoped) | `DocPro.Data/Projects` | Holds `int? ProjectId`; `Set(int)` once per scope/page |
| `DocProDbContext.CurrentProjectId` | `DocPro.Data` | `int?` read by the query filters |
| Project filter convention | `DocProDbContext.OnModelCreating` | For every project-scoped entity: named filter `"Project"`: `EF.Property<int>(e, "ProjectId") == CurrentProjectId`. `Document`'s soft-delete filter becomes the named filter `"SoftDelete"` alongside it |
| `ProjectScopedDbContextFactory` (scoped) | `DocPro.Data/Projects` | Creates contexts from the registered `DbContextOptions<DocProDbContext>` and sets `CurrentProjectId` from `IProjectContext`. Replaces the `IDbContextFactory<DocProDbContext>` registration that services consume |
| Project stamping | `DocProDbContext.SaveChanges` / `SaveChangesAsync` overrides | Sets `ProjectId` on `Added` project-scoped entries from `CurrentProjectId`; **throws** if it is null; throws if an entry's `ProjectId` differs from `CurrentProjectId`. An override rather than an interceptor so that every way of creating the context — DI, the test fixture, design time — gets it |
| `IProjectAccess` | `DocPro.Data/Projects` | `CanAccessAsync(ClaimsPrincipal, projectId)`, `GetAccessibleProjectsAsync(ClaimsPrincipal)`: Administrator → any project; Cataloguer → member **and** active |

### 4.2 Fail-closed rules

- `CurrentProjectId == null` ⇒ the filter matches no rows.
- Inserting a project-scoped entity with no current project throws.
- `IgnoreQueryFilters()` with no arguments disables **every** filter, the project filter included.
  Code that means "include soft-deleted records" must call `IgnoreQueryFilters(["SoftDelete"])`.
  The six existing bare calls (`CategoryService`, `DocumentTypeService`, `PublishingOutboxWorker`)
  are converted, and a test fails the build if a bare call reappears under `src/`.
- Crossing projects requires an explicit `IgnoreQueryFilters(["Project"])`. Allowed call sites are
  exactly:
  - the `/files/{id}` lookup (§5.3);
  - per-project counts (documents, pending/failed syncs, setup checklist) on `/admin/projects` and
    the picker cards — grouped by `ProjectId` and only for projects the user can access;
  - the "same Omeka in another project" warning in `ProjectSettingsGuard` (§6.5);
  - `ProjectAdministrationService.DeleteAsync` (§6.1) — it targets one explicit project id, not the
    current one, to delete every row scoped to it.

  `IProjectAccess` and project administration query `Projects` / `ProjectMembers`, which are
  unfiltered, so they need none. Any new call site is a review flag.

### 4.3 Operation boundaries

Services already create one short-lived context per operation through `IDbContextFactory`, so the
project is captured at the start of each operation. An operation in flight keeps its project even
if the user navigates to another project mid-way; the composite FKs are the backstop against any
remaining mix-up.

The Identity stores, Data Protection key persistence and startup migration keep using the scoped
`DocProDbContext` registration; none of their tables are project-scoped.

## 5. Request / page flow

### 5.1 Routes

| Global | Per project |
|---|---|
| `/` — project picker | `/p/{slug}/documents`, `/p/{slug}/documents/new`, `/p/{slug}/documents/{id:int}` |
| `/admin/projects` | `/p/{slug}/admin/storage` (today `/admin/settings`) |
| `/admin/users` | `/p/{slug}/admin/publishing`, `/p/{slug}/admin/publishing/schema` |
| `/admin/shortcuts` | `/p/{slug}/admin/categories`, `document-types`, `fields`, `vocabularies`, `sync` |

Old routes (`/documents`, `/admin/categories`, …) are removed. Admin pages keep
`[Authorize(Roles = Administrator)]`; document pages keep `[Authorize]`.

### 5.2 `ProjectPageBase`

Pages use per-page interactivity (`InteractiveServerNoPrerender`), so `Routes.razor` and
`MainLayout` render in the HTTP request's scope while the page runs in the circuit's scope. The
project therefore **cannot** be set by the router or layout; each project page sets it itself.

Every per-project page inherits `ProjectPageBase : ComponentBase`, which overrides
`SetParametersAsync` to, before the derived page's `OnInitialized{Async}`:

1. bind `[Parameter] string Slug`;
2. resolve the project by slug;
3. check `IProjectAccess.CanAccessAsync` against the current user;
4. on failure navigate to `/not-found` without running the page's lifecycle (no 403 — do not
   reveal that the project exists). `NavigationManager.NotFound()` is not usable here: with
   per-page interactivity and prerendering off it is a no-op once the page is interactive;
5. on success call `IProjectContext.Set(projectId)`, expose `Project` (id, name, slug, active) to
   the page and continue the normal lifecycle.

The check repeats on every navigation, so removing a member takes effect on their next click.

### 5.3 `/files/{id}`

The endpoint has no slug. It loads the file with `IgnoreQueryFilters(["Project"])` while keeping
soft-delete semantics (join to a non-deleted document), then checks
`IProjectAccess.CanAccessAsync(user, file.ProjectId)`. No access ⇒ **404**. Rate limiting and the
existing response hardening are unchanged.

### 5.4 Background workers

`PublishingOutboxWorker` and `ReconciliationWorker` change their tick to:

```
foreach active project:
    await using scope = scopeFactory.CreateAsyncScope()
    scope.IProjectContext.Set(project.Id)
    using logger.BeginScope({ ProjectId, ProjectSlug })
    try   { existing per-tick logic, unchanged, using scoped services }
    catch { log; continue with next project }
```

The publishing target is resolved per project; a project whose publishing is disabled is skipped
exactly as the whole app is skipped today. Batch size applies per project. The reconciliation
cursor is per project because `ReconciliationRuns` is project-scoped.

### 5.5 Resolvers and settings services

- `IProjectSettingsService` — same API as `IInstanceSettingsService`, reads/writes
  `ProjectSettings` for the current project (via the filter + `SaveChanges` stamping).
- `DocumentStorageResolver`, `PublishingTargetResolver`, `BasicFieldLayoutService` and the
  publishing/sideload settings readers switch from `IInstanceSettingsService` to
  `IProjectSettingsService`. Their public signatures (`GetActiveAsync()`) do not change — "active"
  now means "the current project's".
- `ShortcutService` stays on `IInstanceSettingsService`.

### 5.6 Picker, last project, clipboard

- After login and on `/`: if the user can access exactly one project, or `LastProjectId` is still
  accessible, redirect to `/p/{slug}/documents`; otherwise show project cards (name, document
  count, pending/failed syncs; Administrators also see inactive projects, badged).
- `ProjectPageBase` updates `LastProjectId` when it differs from the opened project.
- The header shows the current project's name and a "Change project" link to `/`.
- `DocumentClipboard` is keyed by (user, project) instead of user.

## 6. Admin UI

### 6.1 Global: `/admin/projects`

MudTable with Name, Slug, Status, Members count, Documents count and a setup checklist
(Storage ✓/✗, Omeka ✓/off, Schema imported ✓/✗).

- **New project** popup: Name, Slug. Slug is pre-filled by Greek→Latin transliteration of the name
  (e.g. "Αρχείο Δήμου" → `archeio-dimou`), editable, validated as `^[a-z0-9]+(-[a-z0-9]+)*$`, max
  100, unique. On save, navigate to `/p/{slug}/admin/storage`.
- **Edit**: Name only. Slug is immutable (bookmarks and links never break).
- **Deactivate / Activate** with confirmation. Pending outbox rows stay pending and resume on
  reactivation.
- **Delete**: permanently removes the project and every row scoped to it (categories, document
  types, fields, templates, vocabularies, documents, files, outbox, reconciliation runs, publishing
  mappings, settings, memberships). Behind a warning naming the record count and a typed
  confirmation of the project's slug — this cannot be undone. Scan files in storage and items
  already pushed to Omeka S are not touched.
- **Members** popup: multi-select of Cataloguers.

### 6.2 Global: `/admin/users`

The Cataloguer edit popup gains a "Projects" multi-select MudSelect writing the same `ProjectMembers` rows.
Administrators show "All projects" instead.

### 6.3 Per project: `/p/{slug}/admin/*`

The existing admin pages, moved and scoped by the filter; behaviour otherwise unchanged,
including the connection-test buttons.

### 6.4 Navigation menu

- Cataloguer: project name + "Change project"; **Documents**.
- Administrator inside a project: Documents; "Project settings" (Storage, Publishing, Schema
  import, Categories, Document types, Fields, Vocabularies, Sync); "System" (Projects, Users,
  Shortcuts).
- Administrator on `/` or a global admin page: "System" only.

### 6.5 Guardrails on saving project settings

| Change | Condition | Behaviour |
|---|---|---|
| Omeka `BaseUrl` | project has any document with `ExternalItemId` | **Blocked** with explanation |
| Omeka keys | — | Allowed |
| Omeka `Enabled` → off | — | Allowed (existing §6.7 behaviour) |
| Storage `Provider` or root path (`RootPath` / `FtpsRemoteRootPath` / `SftpRemoteRootPath`) | project has any `DocumentFiles` row | **Blocked** with explanation |
| Storage host / port / credentials | project has files | Allowed with warning |
| Omeka `BaseUrl` equal to another project's | — | Warning (reconciliation will report the other project's items as unknown) |

Guardrail checks live in a `ProjectSettingsGuard` service in `DocPro.Data` so they are testable
without the UI.

## 7. Error handling

| Situation | Behaviour |
|---|---|
| Project storage not configured | Entry screen shows a friendly message; Administrators get a link to `/p/{slug}/admin/storage` |
| Administrator opens an inactive project | Allowed, with an "Inactive project" banner stating that publishing is queued until reactivation |
| Cataloguer opens a non-member or inactive project | Not Found page |
| Worker fails for one project | Logged with `ProjectId`/`ProjectSlug` scope; other projects continue |
| Save with no current project | `InvalidOperationException` from the `SaveChanges` stamping — a programming error, logged |
| Guardrail violation | Validation message on the settings page; nothing saved |

## 8. Testing

**Isolation (highest priority)**
- Model test: every project-scoped entity has a `"Project"` query filter and composite FKs to
  each project-scoped principal it references; every entity with a `ProjectId` property is
  project-scoped except `ProjectMembers`; no bare `IgnoreQueryFilters()` under `src/`.
- Integration (existing `SqlServerFixture`):
  - rows in project A are invisible with context B;
  - null context returns no rows;
  - insert with null context throws;
  - modifying an entity into another project throws;
  - SQL Server rejects a document whose category belongs to another project.
- `/files/{id}`: non-member → 404, member → file, Administrator → file.

**Behaviour**
- Outbox worker with two projects: one target failing, the other publishes.
- Reconciliation per project keeps independent cursors.
- Migration: an empty pre-migration database upgrades to no projects, no members, and
  `InstanceSettings` left with only `EntryForm:Shortcuts`; a pre-migration database that already
  holds catalogue data (e.g. a `Category`) makes the migration throw and roll back, leaving the
  schema and the data exactly as they were.
- `ProjectSettingsGuard`: each row of §6.5.
- `IProjectAccess`: admin / member / non-member / inactive.
- Slug generator: Greek transliteration, accents, final sigma, punctuation, collisions.
- `ProjectAdministrationService.DeleteAsync`: deletes every row scoped to the project and leaves
  other projects alone; reports not found for a missing project.

**Existing tests**
- `TestDatabase` creates a project named `default` and sets `IProjectContext`, so current tests run
  unchanged apart from setup.

## 9. Implementation order

1. **Data & isolation** — entities, shadow `ProjectId`, filters, composite FKs, stamping, scoped
   factory, migration, isolation and model tests.
2. **Settings, resolvers, workers** — `ProjectSettingsService`, resolver switch, per-project worker
   loop, worker and migration tests.
3. **Routing & access** — `IProjectAccess`, `ProjectPageBase`, page moves to `/p/{slug}/…`,
   `/files` check.
4. **Admin UI** — `/admin/projects`, members (both sides), `ProjectSettingsGuard`.
5. **Experience** — picker, `LastProjectId`, menus, banners, per-project clipboard.
6. **Docs** — PLAN.md D18 and amendments (§2), `docs/data-model.md`.
