# Multi-project Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One DocPro deployment hosts several projects, each with its own Omeka S connection, storage provider, schema, records and members.

**Architecture:** Every project-scoped table gets a shadow `ProjectId` column, a named EF Core query filter `"Project"` bound to `DocProDbContext.CurrentProjectId`, and composite foreign keys `(XId, ProjectId)` so SQL Server itself rejects cross-project references. A scoped `IProjectContext` carries the current project; a scoped context factory copies it into every `DocProDbContext`. Pages under `/p/{slug}/…` inherit `ProjectPageBase`, which checks access and sets the context before the page loads; workers loop over active projects with one DI scope each.

**Tech Stack:** .NET 10 / C# 14, ASP.NET Core Blazor (per-page InteractiveServer, no prerender), EF Core 10 (SQL Server, named query filters), ASP.NET Core Identity, DevExpress Blazor, xUnit v3 on Microsoft.Testing.Platform, Testcontainers SQL Server, NSubstitute.

**Spec:** `docs/superpowers/specs/2026-10-05-multi-project-design.md`

## Global Constraints

- Target `net10.0` / C# 14 only (inherited from `Directory.Build.props`; do not add TFMs).
- The engine projects (`DocPro.DynamicForms`, `DocPro.Storage`, `DocPro.Publishing*`) must not reference `DocPro.Data` (PLAN.md §3.2). Do not add properties to their entity classes — `ProjectId` is a shadow property.
- Shadow property name: `ProjectId`. Filter names: `"Project"` and `"SoftDelete"`. Use the constants in `ProjectScoping`, never string literals.
- `IgnoreQueryFilters()` with no arguments is forbidden under `src/` — use `IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName])` or `IgnoreQueryFilters([ProjectScoping.FilterName])`.
- Cross-project reads (`IgnoreQueryFilters([ProjectScoping.FilterName])`) are allowed only in: `DocumentService.FindFileAcrossProjectsAsync`, `ProjectStatisticsService`, `ProjectAdministrationService.ListAsync`, `ProjectSettingsGuard` (shared-BaseUrl warning).
- Project secrets use Data Protection purpose `"DocPro.InstanceSetting.v1"` — the same as `InstanceSettingsService`.
- No Greek or English UI text hard-coded in `.razor` files: every string goes through `IStringLocalizer<T>` with a neutral (Greek) `.resx` and an `.en.resx` under `src/DocPro.Web/Resources/<same path as component>` (PLAN.md §8).
- Admin pages: `@attribute [Authorize(Roles = DocProRoles.Administrator)]`. Document pages: `@attribute [Authorize]`. Every page: `@rendermode DocProRenderModes.InteractiveServerNoPrerender`.
- Access denied to a project ⇒ navigate to `/not-found` (never 403). `/files/{id}` without access ⇒ `404`.
- Slugs: `^[a-z0-9]+(-[a-z0-9]+)*$`, max 100 chars, unique, immutable after creation.
- Tests: `dotnet test --project <test csproj> [--filter-class "<pattern>"] [--filter-method "<pattern>"]` (native MTP mode, xUnit v3). Integration tests need Docker running.
- Commit after each task; messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

Inputs and conditions the spec implies but no feature test would naturally exercise — each has a pinned test in the owning task:

1. **A Cataloguer is removed from a project while their tab is open** — their next navigation must be refused. Pinned in Task 6 (`ProjectAccessTests.Removing_a_member_revokes_access_immediately`).
2. **`LastProjectId` points at a project the user no longer belongs to (or that was deactivated)** — landing must ignore it, not redirect into a not-found page. Pinned in Task 6 (`ProjectAccessTests.Landing_ignores_a_last_project_that_is_no_longer_accessible`).
3. **Project names that transliterate to nothing or to edge cases** ("!!!", final sigma "ς", accents, digits, 150-char names) — slug suggestion must return a valid slug or empty, never an invalid one. Pinned in Task 6 (`ProjectSlugTests`).
4. **Storage root path re-saved with only a trailing slash or case-preserving whitespace difference** (`/scans` vs `/scans/ `) — the guard must not treat it as a relocation and block the admin. Pinned in Task 11 (`ProjectSettingsGuardTests.Trailing_slash_and_whitespace_are_not_a_relocation`).
5. **An unpublish row for a soft-deleted record in a non-default project** — the worker must still find the record (soft-delete bypass only, project filter kept). Pinned in Task 5 (`PublishingOutboxWorkerTests.Unpublishing_a_soft_deleted_record_in_another_project_still_runs`).

---

## File Map

**DocPro.Data — new (`src/DocPro.Data/Projects/`)**

| File | Responsibility |
|---|---|
| `Project.cs`, `ProjectMember.cs`, `ProjectSetting.cs` | Entities |
| `ProjectScoping.cs` | Constants, `IsProjectScoped()` configuration extension, model helpers |
| `IProjectContext.cs`, `ProjectContext.cs` | Scoped "current project" holder |
| `ProjectScopedDbContextFactory.cs` | Scoped `IDbContextFactory<DocProDbContext>` that stamps `CurrentProjectId` |
| `DocProDataServiceCollectionExtensions.cs` | `AddDocProDbContext(...)` registration |
| `IProjectSettingsService.cs`, `ProjectSettingsService.cs` | Per-project settings with secret protection |
| `ProjectSummary.cs`, `IProjectAccess.cs`, `ProjectAccess.cs` | Who may open which project; landing; last project |
| `ProjectSlug.cs` | Slug suggestion (Greek→Latin) and validation |
| `ProjectOverview.cs`, `ProjectAdministrationError.cs`, `ProjectAdministrationResult.cs`, `IProjectAdministrationService.cs`, `ProjectAdministrationService.cs` | Create / rename / (de)activate / members |
| `ProjectStatistics.cs`, `IProjectStatisticsService.cs`, `ProjectStatisticsService.cs` | Per-project counts for picker cards |
| `ProjectScopes.cs` | Worker helper: list active projects, open a scope for one |
| `StorageLocation.cs`, `SettingsGuardMessage.cs`, `SettingsGuardResult.cs`, `IProjectSettingsGuard.cs`, `ProjectSettingsGuard.cs` | Guardrails when saving project settings |

**DocPro.Data — new elsewhere:** `Configurations/ProjectConfiguration.cs`, `Configurations/ProjectMemberConfiguration.cs`, `Configurations/ProjectSettingConfiguration.cs`, `Storage/StorageNotConfiguredException.cs`, `Cataloguing/ProjectFile.cs`, `Migrations/<timestamp>_AddProjects.cs` (+ Designer, snapshot update).

**DocPro.Data — modified:** `DocProDbContext.cs`, `Identity/ApplicationUser.cs`, the 12 existing scoped `Configurations/*.cs`, `Settings/InstanceSettingsService.cs`, `Cataloguing/{CategoryService,DocumentTypeService,DocumentService,IDocumentService,DocumentReferences}.cs`, `Publishing/{PublishingOutboxWorker,ReconciliationWorker,PublishingTargetResolver,IPublishingTargetResolver,MediaIngestSnapshotBuilder,PublishingSchemaImportService}.cs`, `Storage/{DocumentStorageResolver,IDocumentStorageResolver,DocumentFileContentReader}.cs`, `Metadata/BasicFieldLayoutService.cs`.

**DocPro.Web — new:** `Components/Projects/{ProjectPageGate.cs,ProjectPageBase.cs,ProjectBanner.razor}`, `Components/Layout/LayoutProject.cs`, `Components/Pages/Admin/Projects.razor`, `ProjectFileAccess.cs`, resx files listed per task.

**DocPro.Web — modified:** `Program.cs`, `FileEndpoints.cs`, `Services/DocumentClipboard.cs`, `Components/_Imports.razor`, `Components/Layout/{NavMenu.razor,NavMenu.razor.css,MainLayout.razor}`, `Components/Pages/{Home.razor,Home.razor.css}`, `Components/Pages/Documents/{DocumentList,DocumentEntry,StorageFilePicker}.razor`, `Components/Pages/Admin/{AppSettings,PublishingSettings,SchemaImport,Categories,DocumentTypes,FieldDefinitions,Vocabularies,SyncAdministration,Users}.razor`, `wwwroot/css/admin.css`.

**Tests — new:** `tests/DocPro.Data.Tests/{ProjectModelTests,ProjectScopedDbContextFactoryTests,ProjectSlugTests,DocumentStorageResolverTests}.cs`, `tests/DocPro.Data.IntegrationTests/{ProjectIsolationTests,AddProjectsMigrationTests,ProjectSettingsServiceTests,ReconciliationWorkerTests,ProjectAccessTests,ProjectAdministrationServiceTests,ProjectSettingsGuardTests}.cs`, `tests/DocPro.Web.Tests/{FileAccessTests,DocumentClipboardTests,ProjectPageGateTests,LayoutProjectTests}.cs`.

**Tests — modified:** `tests/DocPro.Data.IntegrationTests/{TestDatabase,SqlServerFixture,Catalogue,PublishingOutboxWorkerTests,PublishingSchemaImportServiceTests,DocumentServiceTests}.cs`, `tests/DocPro.Data.Tests/DocumentFileContentReaderTests.cs`, `tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj`.

**Docs:** `PLAN.md`, `docs/data-model.md`.

---

### Task 1: Project entities, shadow `ProjectId`, named filters and stamping

**Files:**
- Create: `src/DocPro.Data/Projects/Project.cs`, `src/DocPro.Data/Projects/ProjectMember.cs`, `src/DocPro.Data/Projects/ProjectSetting.cs`, `src/DocPro.Data/Projects/ProjectScoping.cs`
- Create: `src/DocPro.Data/Configurations/ProjectConfiguration.cs`, `ProjectMemberConfiguration.cs`, `ProjectSettingConfiguration.cs`
- Modify: `src/DocPro.Data/DocProDbContext.cs`, `src/DocPro.Data/Identity/ApplicationUser.cs`
- Modify: `src/DocPro.Data/Configurations/{Category,SubCategory,DocumentType,Document,DocumentFile,SyncOutbox,ReconciliationRun,FormTemplate,FieldDefinition,Vocabulary,VocabularyTerm,PublishingMapping}Configuration.cs`
- Modify: `src/DocPro.Data/Cataloguing/CategoryService.cs:46,90,184`, `src/DocPro.Data/Cataloguing/DocumentTypeService.cs:45`, `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs:100,131`
- Test: `tests/DocPro.Data.Tests/ProjectModelTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `DocPro.Data.Projects.Project { int Id; string Name; string Slug; bool IsActive; DateTimeOffset CreatedAt; string? CreatedBy }`
  - `DocPro.Data.Projects.ProjectMember { int ProjectId; string UserId }`
  - `DocPro.Data.Projects.ProjectSetting { string Section; string Key; string Value; bool IsSecret }` (scoped)
  - `ProjectScoping.PropertyName = "ProjectId"`, `ProjectScoping.FilterName = "Project"`, `ProjectScoping.SoftDeleteFilterName = "SoftDelete"`
  - `EntityTypeBuilder<T>.IsProjectScoped()`, `IReadOnlyEntityType.IsProjectScoped()`
  - `DocProDbContext.CurrentProjectId { get; set; } : int?`; `DbSet<Project> Projects`, `DbSet<ProjectMember> ProjectMembers`, `DbSet<ProjectSetting> ProjectSettings`
  - `ApplicationUser.LastProjectId : int?`

> After this task the unit tests pass but the **integration tests fail** (the model has pending changes until Task 2 adds the migration). Task 2 must follow immediately.

- [ ] **Step 1: Write the failing model tests**

Create `tests/DocPro.Data.Tests/ProjectModelTests.cs`:

```csharp
using System.Text.RegularExpressions;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Tests;

/// <summary>
/// The structural guarantees behind project isolation (spec §3.3–§4.2). Each of these is a mistake
/// that compiles, passes every feature test written for the happy path, and leaks one project's
/// records into another — so the model itself is what gets checked.
/// </summary>
public sealed partial class ProjectModelTests
{
    private static readonly ServiceProvider IdentityServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    private static readonly HashSet<Type> ExpectedScoped =
    [
        typeof(Category), typeof(SubCategory), typeof(DocumentType), typeof(Document), typeof(DocumentFile),
        typeof(SyncOutbox), typeof(ReconciliationRun), typeof(FormTemplate), typeof(FieldDefinition),
        typeof(Vocabulary), typeof(VocabularyTerm), typeof(PublishingMapping), typeof(ProjectSetting),
    ];

    private static DocProDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<DocProDbContext>()
            .UseSqlServer("Server=unused;Database=unused")
            .UseApplicationServiceProvider(IdentityServices)
            .Options);

    [Fact]
    public void Exactly_the_project_data_is_project_scoped()
    {
        using var db = CreateContext();

        var scoped = db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()).Select(t => t.ClrType).ToHashSet();

        Assert.Equal(ExpectedScoped, scoped);
    }

    [Fact]
    public void Every_scoped_entity_has_the_project_filter()
    {
        using var db = CreateContext();

        foreach (var entityType in db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            Assert.Contains(entityType.GetDeclaredQueryFilters(), f => f.Key == ProjectScoping.FilterName);
        }
    }

    [Fact]
    public void Only_project_members_carry_a_project_id_without_being_scoped()
    {
        using var db = CreateContext();

        var unscopedWithProjectId = db.Model.GetEntityTypes()
            .Where(t => !t.IsProjectScoped() && t.FindProperty(ProjectScoping.PropertyName) is not null)
            .Select(t => t.ClrType)
            .ToList();

        Assert.Equal([typeof(ProjectMember)], unscopedWithProjectId);
    }

    [Fact]
    public void References_between_scoped_entities_include_the_project_on_both_sides()
    {
        using var db = CreateContext();

        foreach (var entityType in db.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            foreach (var foreignKey in entityType.GetForeignKeys().Where(fk => fk.PrincipalEntityType.IsProjectScoped()))
            {
                Assert.Contains(foreignKey.Properties, p => p.Name == ProjectScoping.PropertyName);
                Assert.Contains(foreignKey.PrincipalKey.Properties, p => p.Name == ProjectScoping.PropertyName);
            }
        }
    }

    [Fact]
    public void Soft_delete_is_a_named_filter_so_it_can_be_bypassed_alone()
    {
        using var db = CreateContext();

        var filters = db.Model.FindEntityType(typeof(Document))!.GetDeclaredQueryFilters();

        Assert.Contains(filters, f => f.Key == ProjectScoping.SoftDeleteFilterName);
        Assert.DoesNotContain(filters, f => f.IsAnonymous);
    }

    [Fact]
    public void No_source_file_bypasses_every_filter_at_once()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => BareIgnoreQueryFilters().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DocPro.Template.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("DocPro.Template.slnx not found above the test output.");
    }

    [GeneratedRegex(@"IgnoreQueryFilters\(\s*\)")]
    private static partial Regex BareIgnoreQueryFilters();
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*ProjectModelTests"`
Expected: build FAILS — `ProjectScoping`, `ProjectSetting`, `ProjectMember` do not exist.

- [ ] **Step 3: Add the entities**

Create `src/DocPro.Data/Projects/Project.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// A collection catalogued inside this deployment, with its own publishing target, storage and
/// schema (spec 2026-10-05 §3.1). Never deleted: <see cref="IsActive"/> false hides it from the
/// picker and stops the workers, and every record stays where it is.
/// </summary>
public class Project
{
    public int Id { get; init; }

    public required string Name { get; set; }

    /// <summary>The URL segment, <c>/p/{slug}/…</c>. Fixed once created so links and bookmarks never break.</summary>
    public required string Slug { get; init; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; init; }

    public string? CreatedBy { get; init; }
}
```

Create `src/DocPro.Data/Projects/ProjectMember.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// A Cataloguer who may open a project. Administrators are never listed here — the role alone
/// opens every project (spec §1.1). Deliberately not project-scoped: it is read before any
/// project is current, to decide which one may become current.
/// </summary>
public class ProjectMember
{
    public int ProjectId { get; init; }

    public required string UserId { get; init; }
}
```

Create `src/DocPro.Data/Projects/ProjectSetting.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// One per-project setting — the project's half of what <see cref="Settings.InstanceSetting"/>
/// used to hold (Omeka, storage, basic field layout). Secret values are protected at rest by
/// <c>ProjectSettingsService</c>; never read <see cref="Value"/> directly when
/// <see cref="IsSecret"/> is true.
/// </summary>
public class ProjectSetting
{
    public required string Section { get; init; }

    public required string Key { get; init; }

    public required string Value { get; set; }

    public bool IsSecret { get; set; }
}
```

Modify `src/DocPro.Data/Identity/ApplicationUser.cs` — add after `DisplayName`:

```csharp
    /// <summary>
    /// The project this user opened last, so signing in lands them back in it. No foreign key: a
    /// project they have since lost access to is simply ignored (<c>IProjectAccess.GetLandingAsync</c>).
    /// </summary>
    public int? LastProjectId { get; set; }
```

- [ ] **Step 4: Add `ProjectScoping`**

Create `src/DocPro.Data/Projects/ProjectScoping.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Projects;

/// <summary>
/// How a table becomes part of one project (spec §3.3). <c>ProjectId</c> is a shadow property:
/// five of the scoped entities live in <c>DocPro.DynamicForms</c>, which may not reference this
/// assembly (PLAN.md §3.2), so there is no base class or interface they could share.
/// </summary>
public static class ProjectScoping
{
    public const string PropertyName = "ProjectId";

    /// <summary>The named query filter that limits every scoped query to <c>DocProDbContext.CurrentProjectId</c>.</summary>
    public const string FilterName = "Project";

    /// <summary>
    /// <c>Document</c>'s soft-delete filter. Named so it can be bypassed on its own:
    /// <c>IgnoreQueryFilters()</c> without arguments would drop the project filter with it.
    /// </summary>
    public const string SoftDeleteFilterName = "SoftDelete";

    private const string AnnotationName = "DocPro:ProjectScoped";

    /// <summary>
    /// Adds the shadow <c>ProjectId</c>, its foreign key to <see cref="Project"/> and the marker the
    /// filter convention and stamping in <see cref="DocProDbContext"/> look for. Restrict, not
    /// cascade: projects are never deleted, and a cascade here would give SQL Server multiple
    /// cascade paths into every child table.
    /// </summary>
    public static EntityTypeBuilder<TEntity> IsProjectScoped<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        builder.Property<int>(PropertyName);
        builder.HasOne<Project>().WithMany().HasForeignKey(PropertyName).OnDelete(DeleteBehavior.Restrict);
        builder.HasAnnotation(AnnotationName, true);
        return builder;
    }

    public static bool IsProjectScoped(this IReadOnlyEntityType entityType) =>
        entityType.FindAnnotation(AnnotationName)?.Value is true;
}
```

- [ ] **Step 5: Add the three new configurations**

Create `src/DocPro.Data/Configurations/ProjectConfiguration.cs`:

```csharp
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.Slug).HasMaxLength(100);
        builder.Property(p => p.CreatedBy).HasMaxLength(200);

        builder.HasIndex(p => p.Slug).IsUnique();
    }
}
```

Create `src/DocPro.Data/Configurations/ProjectMemberConfiguration.cs`:

```csharp
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> builder)
    {
        builder.HasKey(m => new { m.ProjectId, m.UserId });

        builder.Property(m => m.UserId).HasMaxLength(450);

        builder.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // Deleting a user takes their memberships with them; nothing else points at a membership.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
```

Create `src/DocPro.Data/Configurations/ProjectSettingConfiguration.cs`:

```csharp
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ProjectSettingConfiguration : IEntityTypeConfiguration<ProjectSetting>
{
    public void Configure(EntityTypeBuilder<ProjectSetting> builder)
    {
        builder.IsProjectScoped();

        builder.HasKey(ProjectScoping.PropertyName, nameof(ProjectSetting.Section), nameof(ProjectSetting.Key));

        builder.Property(s => s.Section).HasMaxLength(100);
        builder.Property(s => s.Key).HasMaxLength(100);
    }
}
```

- [ ] **Step 6: Scope the twelve existing configurations**

Apply exactly these changes (keep every existing line not mentioned):

`CategoryConfiguration.cs` — replace the body of `Configure` with:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Category.Id), ProjectScoping.PropertyName);

        builder.Property(c => c.Name).HasMaxLength(200);
        builder.Property(c => c.ExternalItemSetId).HasMaxLength(100);

        builder.HasMany(c => c.SubCategories)
            .WithOne()
            .HasForeignKey(nameof(SubCategory.CategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Category.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
```

`SubCategoryConfiguration.cs` — insert at the top of `Configure`:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(SubCategory.Id), ProjectScoping.PropertyName);
```

`DocumentTypeConfiguration.cs` — insert at the top of `Configure`:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(DocumentType.Id), ProjectScoping.PropertyName);
```

`DocumentConfiguration.cs`:
- insert at the top of `Configure`:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Document.Id), ProjectScoping.PropertyName);
```

- replace `builder.HasQueryFilter(d => !d.IsDeleted);` with:

```csharp
        builder.HasQueryFilter(ProjectScoping.SoftDeleteFilterName, d => !d.IsDeleted);
```

- replace the three `HasOne<Category>/<SubCategory>/<DocumentType>` blocks with:

```csharp
        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(nameof(Document.CategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Category.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SubCategory>()
            .WithMany()
            .HasForeignKey(nameof(Document.SubCategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(SubCategory.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<DocumentType>()
            .WithMany()
            .HasForeignKey(nameof(Document.DocumentTypeId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(DocumentType.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);
```

`DocumentFileConfiguration.cs` — insert `builder.IsProjectScoped();` at the top; replace the `HasOne<Document>()` block with:

```csharp
        builder.HasOne<Document>()
            .WithMany(d => d.Files)
            .HasForeignKey(nameof(DocumentFile.DocumentId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Document.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
```

`SyncOutboxConfiguration.cs` — insert `builder.IsProjectScoped();` at the top; replace the index and FK with:

```csharp
        // The worker reads one project's due rows at a time (spec §5.4).
        builder.HasIndex(ProjectScoping.PropertyName, nameof(SyncOutbox.State), nameof(SyncOutbox.NextAttemptAt));

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(nameof(SyncOutbox.DocumentId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Document.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
```

`ReconciliationRunConfiguration.cs` — insert `builder.IsProjectScoped();` at the top; replace `builder.HasIndex(r => r.StartedAt);` with:

```csharp
        builder.HasIndex(ProjectScoping.PropertyName, nameof(ReconciliationRun.StartedAt));
```

`FormTemplateConfiguration.cs` — insert at the top:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(FormTemplate.Id), ProjectScoping.PropertyName);
```

and replace the `HasOne<DocumentType>()` block, the index and the `HasMany(t => t.Fields)` block with:

```csharp
        builder.HasOne<DocumentType>()
            .WithMany()
            .HasForeignKey(nameof(FormTemplate.DocumentTypeId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(DocumentType.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(ProjectScoping.PropertyName, nameof(FormTemplate.DocumentTypeId), nameof(FormTemplate.State), nameof(FormTemplate.Version));

        builder.HasMany(t => t.Fields)
            .WithOne()
            .HasForeignKey(nameof(FieldDefinition.TemplateId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(FormTemplate.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
```

(keep the existing comments above each block).

`FieldDefinitionConfiguration.cs` — insert `builder.IsProjectScoped();` at the top; replace `builder.HasIndex(f => f.Key);` with `builder.HasIndex(ProjectScoping.PropertyName, nameof(FieldDefinition.Key));`; replace the `HasOne<Vocabulary>()` block with:

```csharp
        builder.HasOne<Vocabulary>()
            .WithMany()
            .HasForeignKey(nameof(FieldDefinition.VocabularyId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);
```

`VocabularyConfiguration.cs` — insert at the top:

```csharp
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName);
```

and replace the `HasMany(v => v.Terms)` block with:

```csharp
        builder.HasMany(v => v.Terms)
            .WithOne()
            .HasForeignKey(nameof(VocabularyTerm.VocabularyId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
```

`VocabularyTermConfiguration.cs` — insert `builder.IsProjectScoped();` at the top.

`PublishingMappingConfiguration.cs` — insert `builder.IsProjectScoped();` at the top; replace `builder.HasIndex(m => m.SourceKey).IsUnique();` with:

```csharp
        builder.HasIndex(ProjectScoping.PropertyName, nameof(PublishingMapping.SourceKey)).IsUnique();
```

Every modified configuration needs `using DocPro.Data.Projects;`; the DynamicForms-entity configurations also need `using DocPro.Data.Cataloguing;` where they reference `DocumentType`.

- [ ] **Step 7: Filters and stamping in `DocProDbContext`**

Replace `src/DocPro.Data/DocProDbContext.cs` with:

```csharp
using System.Linq.Expressions;
using DocPro.Data.Cataloguing;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using DocPro.Data.Settings;
using DocPro.DynamicForms;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data;

/// <summary>
/// The application's single DbContext: Identity plus the cataloguing data.
/// One deployment per client (PLAN.md D1) holding several projects (D18): every project-scoped
/// table is filtered to <see cref="CurrentProjectId"/> and stamped with it on insert.
/// Also the Data Protection key store, so encrypted settings survive redeploys without extra
/// infrastructure.
/// </summary>
public class DocProDbContext(DbContextOptions<DocProDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IDataProtectionKeyContext
{
    /// <summary>
    /// The project every scoped query is limited to and every scoped insert is stamped with. Null
    /// fails closed: scoped queries return nothing and scoped saves throw. Set by
    /// <c>ProjectScopedDbContextFactory</c> from the scope's <c>IProjectContext</c>.
    /// </summary>
    public int? CurrentProjectId { get; set; }

    public DbSet<InstanceSetting> InstanceSettings => Set<InstanceSetting>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<ProjectSetting> ProjectSettings => Set<ProjectSetting>();

    public DbSet<FormTemplate> FormTemplates => Set<FormTemplate>();

    public DbSet<FieldDefinition> FieldDefinitions => Set<FieldDefinition>();

    public DbSet<Vocabulary> Vocabularies => Set<Vocabulary>();

    public DbSet<VocabularyTerm> VocabularyTerms => Set<VocabularyTerm>();

    public DbSet<PublishingMapping> PublishingMappings => Set<PublishingMapping>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<SubCategory> SubCategories => Set<SubCategory>();

    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentFile> DocumentFiles => Set<DocumentFile>();

    public DbSet<SyncOutbox> SyncOutboxes => Set<SyncOutbox>();

    public DbSet<ReconciliationRun> ReconciliationRuns => Set<ReconciliationRun>();

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Entity configurations live in separate IEntityTypeConfiguration<T> classes
        // under Configurations/ and are discovered automatically from here.
        builder.ApplyConfigurationsFromAssembly(typeof(DocProDbContext).Assembly);

        ApplyProjectFilters(builder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampProjectIds();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampProjectIds();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// <c>e =&gt; EF.Property&lt;int&gt;(e, "ProjectId") == this.CurrentProjectId</c> on every scoped
    /// entity, built by hand because the entity types are only known at runtime. Referencing the
    /// context instance is what makes EF read <see cref="CurrentProjectId"/> per query rather than
    /// baking one value into the cached model.
    /// </summary>
    private void ApplyProjectFilters(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes().Where(t => t.IsProjectScoped()))
        {
            var entity = Expression.Parameter(entityType.ClrType, "e");
            var projectId = Expression.Call(
                typeof(EF), nameof(EF.Property), [typeof(int)], entity, Expression.Constant(ProjectScoping.PropertyName));
            var current = Expression.Property(Expression.Constant(this), nameof(CurrentProjectId));
            var body = Expression.Equal(Expression.Convert(projectId, typeof(int?)), current);

            entityType.SetQueryFilter(ProjectScoping.FilterName, Expression.Lambda(body, entity));
        }
    }

    /// <summary>
    /// New scoped rows take the current project; anything already carrying another project's id
    /// is refused. Here rather than in an interceptor so every way of building the context — DI,
    /// the integration-test fixture, design time — gets it without registration.
    /// </summary>
    private void StampProjectIds()
    {
        ChangeTracker.DetectChanges();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached || !entry.Metadata.IsProjectScoped())
            {
                continue;
            }

            var current = CurrentProjectId ?? throw new InvalidOperationException(
                $"Cannot save {entry.Metadata.DisplayName()} without a current project. Set IProjectContext before touching project data.");

            var property = entry.Property(ProjectScoping.PropertyName);
            var value = (int)property.CurrentValue!;

            if (entry.State == EntityState.Added && value == 0)
            {
                property.CurrentValue = current;
            }
            else if (value != current)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.DisplayName()} belongs to project {value}, not the current project {current}.");
            }
        }
    }
}
```

- [ ] **Step 8: Replace the six bare `IgnoreQueryFilters()` calls**

In each of these lines change `IgnoreQueryFilters()` to `IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName])` and add `using DocPro.Data.Projects;` to the file:

- `src/DocPro.Data/Cataloguing/CategoryService.cs:46`, `:90`, `:184`
- `src/DocPro.Data/Cataloguing/DocumentTypeService.cs:45`
- `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs:100`, `:131`

Also update the comment in `src/DocPro.Data/Cataloguing/DocumentReferences.cs:16` from `over <c>IgnoreQueryFilters()</c>` to `over the soft-delete bypass (<c>IgnoreQueryFilters([SoftDelete])</c>)` — the comment would otherwise match the guard test's regex.

- [ ] **Step 9: Run the model tests to verify they pass**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj`
Expected: PASS (all tests in the project, including the six new ones).

- [ ] **Step 10: Commit**

```bash
git add src/DocPro.Data tests/DocPro.Data.Tests/ProjectModelTests.cs
git commit -m "Add projects to the model: shadow ProjectId, named filters, stamping

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: `AddProjects` migration, test fixture, isolation and upgrade tests

**Files:**
- Create: `src/DocPro.Data/Migrations/<timestamp>_AddProjects.cs` (+ `.Designer.cs`; `DocProDbContextModelSnapshot.cs` updated by the tool)
- Modify: `tests/DocPro.Data.IntegrationTests/TestDatabase.cs`, `tests/DocPro.Data.IntegrationTests/SqlServerFixture.cs`
- Modify: `tests/DocPro.Data.Tests/ProjectModelTests.cs` (one test added)
- Test: `tests/DocPro.Data.IntegrationTests/ProjectIsolationTests.cs`, `tests/DocPro.Data.IntegrationTests/AddProjectsMigrationTests.cs`

**Interfaces:**
- Consumes: everything Task 1 produces.
- Produces (test infrastructure used by every later integration test):
  - `TestDatabase.ProjectId : int` — the project `CreateDbContext()` is scoped to; recreated by every reset (Respawn empties `Projects`).
  - `TestDatabase.CreateDbContext(int? projectId) : DocProDbContext`
  - `TestDatabase.AddProjectAsync(string slug, bool isActive = true) : Task<int>`
  - `SqlServerFixture.ConnectionStringFor(string databaseName) : string` — a database on the shared container that nothing has created or migrated.

- [ ] **Step 1: Add the migration-drift unit test**

Append to `tests/DocPro.Data.Tests/ProjectModelTests.cs` (inside the class):

```csharp
    [Fact]
    public void The_migrations_match_the_model()
    {
        using var db = CreateContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }
```

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-method "*The_migrations_match_the_model"`
Expected: FAIL — `HasPendingModelChanges()` is true.

- [ ] **Step 2: Generate the migration**

Run from the repository root (Development, because outside it `Program.cs` refuses to start without `KeyVault:Uri`):

```bash
dotnet ef migrations add AddProjects --project src/DocPro.Data --startup-project src/DocPro.Web -- --environment Development
```

Expected: `src/DocPro.Data/Migrations/<timestamp>_AddProjects.cs` and `.Designer.cs` created, snapshot updated.

- [ ] **Step 3: Hand-edit the generated `Up` and `Down` methods**

Open `<timestamp>_AddProjects.cs` and make four edits.

(a) Every `migrationBuilder.AddColumn<int>(name: "ProjectId", …, defaultValue: 0)` → change `defaultValue: 0` to `defaultValue: 1`. There are twelve (every scoped table except the new `ProjectSettings`). This is what puts existing rows into the Default project.

(b) Directly after the `migrationBuilder.CreateTable(name: "Projects", …);` statement, insert:

```csharp
            // The Default project every existing row is moved into (spec §3.6). Must exist before
            // the AddForeignKey calls at the end of Up, which check the ProjectId = 1 rows above.
            migrationBuilder.Sql("""
                SET IDENTITY_INSERT [Projects] ON;
                INSERT INTO [Projects] ([Id], [Name], [Slug], [IsActive], [CreatedAt], [CreatedBy])
                VALUES (1, N'Default', N'default', 1, SYSDATETIMEOFFSET(), NULL);
                SET IDENTITY_INSERT [Projects] OFF;
                """);
```

Check that no `AddForeignKey(… principalTable: "Projects" …)` call appears above this insertion point; EF emits them all at the end of `Up`, so it should not.

(c) At the very end of `Up`, append:

```csharp
            // The project's half of InstanceSettings moves across verbatim — ProjectSettingsService
            // uses the same Data Protection purpose, so the ciphertext stays readable (spec §3.2).
            migrationBuilder.Sql("""
                INSERT INTO [ProjectSettings] ([ProjectId], [Section], [Key], [Value], [IsSecret])
                SELECT 1, [Section], [Key], [Value], [IsSecret]
                FROM [InstanceSettings]
                WHERE [Section] IN (N'Omeka', N'Storage') OR ([Section] = N'EntryForm' AND [Key] = N'BasicFields');

                DELETE FROM [InstanceSettings]
                WHERE [Section] IN (N'Omeka', N'Storage') OR ([Section] = N'EntryForm' AND [Key] = N'BasicFields');
                """);

            // Everyone who catalogued before projects existed keeps cataloguing the same records.
            migrationBuilder.Sql("""
                INSERT INTO [ProjectMembers] ([ProjectId], [UserId])
                SELECT 1, ur.[UserId]
                FROM [AspNetUserRoles] ur
                JOIN [AspNetRoles] r ON r.[Id] = ur.[RoleId]
                WHERE r.[Name] = N'Cataloguer';
                """);

            // The default of 1 only served the backfill. Left in place it would quietly file any row
            // inserted outside DocProDbContext under the Default project instead of failing.
            migrationBuilder.Sql("""
                DECLARE @sql nvarchar(max) = N'';
                SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(dc.parent_object_id)) + N'.'
                    + QUOTENAME(OBJECT_NAME(dc.parent_object_id)) + N' DROP CONSTRAINT ' + QUOTENAME(dc.name) + N';'
                FROM sys.default_constraints dc
                JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                WHERE c.name = N'ProjectId';
                EXEC sp_executesql @sql;
                """);
```

(d) At the very start of `Down`, insert:

```csharp
            migrationBuilder.Sql("""
                INSERT INTO [InstanceSettings] ([Section], [Key], [Value], [IsSecret])
                SELECT [Section], [Key], [Value], [IsSecret] FROM [ProjectSettings] WHERE [ProjectId] = 1;
                """);
```

- [ ] **Step 4: Run the drift test to verify it passes**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-method "*The_migrations_match_the_model"`
Expected: PASS.

- [ ] **Step 5: Teach the test fixture about projects**

Replace `tests/DocPro.Data.IntegrationTests/TestDatabase.cs` with:

```csharp
using DocPro.Data.Projects;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn;

namespace DocPro.Data.IntegrationTests;

/// <summary>Also the context factory the services under test are handed, the way the app hands
/// them its project-scoped factory: every context it creates belongs to <see cref="ProjectId"/>.</summary>
public sealed class TestDatabase(string connectionString, Respawner respawner) : IDbContextFactory<DocProDbContext>
{
    /// <summary>
    /// The project <see cref="CreateDbContext()"/> is scoped to. Recreated by every reset: Respawn
    /// empties <c>Projects</c> along with everything else, the migration's Default project included.
    /// </summary>
    public int ProjectId { get; private set; }

    public DocProDbContext CreateDbContext() => CreateDbContext(ProjectId);

    public DocProDbContext CreateDbContext(int? projectId)
    {
        var db = CreateContext(connectionString);
        db.CurrentProjectId = projectId;
        return db;
    }

    public async Task<int> AddProjectAsync(string slug, bool isActive = true)
    {
        await using var db = CreateContext(connectionString);
        var project = new Project { Name = slug, Slug = slug, IsActive = isActive, CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    /// <summary>
    /// IdentityDbContext builds its half of the model from the app's IdentityOptions, so without the
    /// schema version Program.cs sets (passkeys) the model would not be the one the migrations
    /// were generated from, and MigrateAsync rightly refuses it.
    /// </summary>
    private static readonly ServiceProvider IdentityServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    internal static DocProDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<DocProDbContext>()
            .UseSqlServer(connectionString)
            .UseApplicationServiceProvider(IdentityServices)
            .Options);

    internal async Task ResetAsync()
    {
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await respawner.ResetAsync(connection);
        }

        ProjectId = await AddProjectAsync("default");
    }
}
```

In `tests/DocPro.Data.IntegrationTests/SqlServerFixture.cs` add this public method after `GetEmptyDatabaseAsync`:

```csharp
    /// <summary>
    /// A database on the shared container that nothing has created or migrated — for tests that
    /// drive the migrations themselves. Use a unique name per test.
    /// </summary>
    public string ConnectionStringFor(string databaseName) =>
        new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = databaseName }.ConnectionString;
```

- [ ] **Step 6: Run the existing integration suite**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`
Expected: PASS — every existing test runs inside the fixture's default project. If a test fails with "belongs to project", it is building entities in one context and saving them through another with a different `CurrentProjectId`; fix the test to use `_database.CreateDbContext()` for both.

- [ ] **Step 7: Write the isolation tests**

Create `tests/DocPro.Data.IntegrationTests/ProjectIsolationTests.cs`:

```csharp
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// Spec §4.2 against a real SQL Server: the filter hides other projects, a missing project hides
/// everything and refuses writes, and the composite foreign keys make the database itself refuse
/// a record that borrows another project's lookups.
/// </summary>
public sealed class ProjectIsolationTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private int _projectA;
    private int _projectB;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ProjectIsolationTests));
        _projectA = _database.ProjectId;
        _projectB = await _database.AddProjectAsync("other");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Rows_of_one_project_are_invisible_from_another()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var other = _database.CreateDbContext(_projectB);

        Assert.Empty(await other.Categories.ToListAsync(Ct));
    }

    [Fact]
    public async Task Without_a_current_project_nothing_is_visible()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var none = _database.CreateDbContext(null);

        Assert.Empty(await none.Categories.ToListAsync(Ct));
    }

    [Fact]
    public async Task Saving_without_a_current_project_throws()
    {
        await using var none = _database.CreateDbContext(null);
        none.Categories.Add(new Category { Name = "Πολεοδομία" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task A_row_loaded_in_one_project_cannot_be_saved_from_another()
    {
        await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");
        await using var db = _database.CreateDbContext(_projectA);
        var category = await db.Categories.SingleAsync(Ct);

        db.CurrentProjectId = _projectB;
        category.Name = "Μετονομασία";

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Children_added_through_a_navigation_take_the_parents_project()
    {
        await using (var db = _database.CreateDbContext(_projectA))
        {
            var category = new Category { Name = "Δημοτικό Συμβούλιο" };
            category.SubCategories.Add(new SubCategory { Name = "Αποφάσεις" });
            db.Categories.Add(category);
            await db.SaveChangesAsync(Ct);
        }

        await using var read = _database.CreateDbContext(_projectA);
        var projectIds = await read.SubCategories.Select(s => EF.Property<int>(s, ProjectScoping.PropertyName)).ToListAsync(Ct);

        Assert.Equal([_projectA], projectIds);
    }

    [Fact]
    public async Task The_database_refuses_a_record_filed_under_another_projects_category()
    {
        var foreignCategoryId = await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");

        await using var db = _database.CreateDbContext(_projectB);
        var (documentTypeId, templateId) = await AddTypeAndTemplateAsync(db);

        var document = Document.CreateDraft("Πρακτικό 1", new DocumentClassification(foreignCategoryId, null, documentTypeId), templateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        db.Documents.Add(document);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Bypassing_soft_delete_keeps_the_project_filter()
    {
        var categoryId = await AddCategoryAsync(_projectA, "Δημοτικό Συμβούλιο");
        await using (var db = _database.CreateDbContext(_projectA))
        {
            var (documentTypeId, templateId) = await AddTypeAndTemplateAsync(db);
            var document = Document.CreateDraft("Πρακτικό 1", new DocumentClassification(categoryId, null, documentTypeId), templateId);
            document.RecordCreation(DateTimeOffset.UtcNow, "test");
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }

        await using var other = _database.CreateDbContext(_projectB);

        Assert.Equal(0, await other.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).CountAsync(Ct));
    }

    private async Task<int> AddCategoryAsync(int projectId, string name)
    {
        await using var db = _database.CreateDbContext(projectId);
        var category = new Category { Name = name };
        db.Categories.Add(category);
        await db.SaveChangesAsync(Ct);
        return category.Id;
    }

    private static async Task<(int DocumentTypeId, int TemplateId)> AddTypeAndTemplateAsync(DocProDbContext db)
    {
        var documentType = new DocumentType { Name = "Πρακτικό" };
        var template = new FormTemplate { Name = "Πρακτικό", Version = 1, State = FormTemplateState.Published };
        db.AddRange(documentType, template);
        await db.SaveChangesAsync(Ct);
        return (documentType.Id, template.Id);
    }
}
```

- [ ] **Step 8: Write the upgrade test**

Create `tests/DocPro.Data.IntegrationTests/AddProjectsMigrationTests.cs`:

```csharp
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// An installation from before projects, upgraded (spec §3.6): its rows land in Default, its
/// connection settings move with their secrets still readable, its cataloguers become members,
/// and the temporary column defaults are gone.
/// </summary>
public sealed class AddProjectsMigrationTests(SqlServerFixture sqlServer)
{
    private const string LastMigrationBeforeProjects = "20261001122000_RemoveThumbnailPath";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_existing_installation_moves_into_the_default_project()
    {
        var connectionString = sqlServer.ConnectionStringFor($"{nameof(AddProjectsMigrationTests)}_{Guid.NewGuid():N}");
        var protector = new EphemeralDataProtectionProvider().CreateProtector("DocPro.InstanceSetting.v1");
        var protectedPassword = protector.Protect("ftp-secret");

        await using (var db = TestDatabase.CreateContext(connectionString))
        {
            await db.GetService<IMigrator>().MigrateAsync(LastMigrationBeforeProjects, Ct);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO [Categories] ([Name], [IsRetired]) VALUES (N'Δημοτικό Συμβούλιο', 0);
                INSERT INTO [SubCategories] ([CategoryId], [Name], [IsRetired]) SELECT [Id], N'Αποφάσεις', 0 FROM [Categories];
                INSERT INTO [InstanceSettings] ([Section], [Key], [Value], [IsSecret]) VALUES
                    (N'Storage', N'Provider', N'Ftps', 0),
                    (N'Storage', N'FtpsPassword', {0}, 1),
                    (N'Omeka', N'BaseUrl', N'https://omeka.example', 0),
                    (N'EntryForm', N'BasicFields', N'[]', 0),
                    (N'EntryForm', N'Shortcuts', N'[]', 0);
                INSERT INTO [AspNetRoles] ([Id], [Name], [NormalizedName]) VALUES
                    (N'role-cat', N'Cataloguer', N'CATALOGUER'),
                    (N'role-admin', N'Administrator', N'ADMINISTRATOR');
                INSERT INTO [AspNetUsers] ([Id], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                    [EmailConfirmed], [PhoneNumberConfirmed], [TwoFactorEnabled], [LockoutEnabled], [AccessFailedCount]) VALUES
                    (N'user-cat', N'cat@example.org', N'CAT@EXAMPLE.ORG', N'cat@example.org', N'CAT@EXAMPLE.ORG', 1, 0, 0, 1, 0),
                    (N'user-admin', N'admin@example.org', N'ADMIN@EXAMPLE.ORG', N'admin@example.org', N'ADMIN@EXAMPLE.ORG', 1, 0, 0, 1, 0);
                INSERT INTO [AspNetUserRoles] ([UserId], [RoleId]) VALUES (N'user-cat', N'role-cat'), (N'user-admin', N'role-admin');
                """,
                [protectedPassword],
                Ct);
        }

        await using (var db = TestDatabase.CreateContext(connectionString))
        {
            await db.Database.MigrateAsync(Ct);
        }

        await using var scoped = TestDatabase.CreateContext(connectionString);
        scoped.CurrentProjectId = 1;

        var project = await scoped.Projects.SingleAsync(Ct);
        Assert.Equal((1, "default", true), (project.Id, project.Slug, project.IsActive));
        Assert.Equal(1, await scoped.Categories.CountAsync(Ct));
        Assert.Equal(1, await scoped.SubCategories.CountAsync(Ct));

        Assert.Equal(["EntryForm:Shortcuts"], await scoped.InstanceSettings.Select(s => s.Section + ":" + s.Key).ToListAsync(Ct));
        var moved = await scoped.ProjectSettings.OrderBy(s => s.Section).ThenBy(s => s.Key).ToListAsync(Ct);
        Assert.Equal(
            ["EntryForm:BasicFields", "Omeka:BaseUrl", "Storage:FtpsPassword", "Storage:Provider"],
            moved.Select(s => s.Section + ":" + s.Key));
        Assert.Equal("ftp-secret", protector.Unprotect(moved.Single(s => s.Key == "FtpsPassword").Value));

        Assert.Equal(["user-cat"], await scoped.ProjectMembers.Select(m => m.UserId).ToListAsync(Ct));

        var remainingDefaults = await scoped.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*) AS [Value]
            FROM sys.default_constraints dc
            JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
            WHERE c.name = N'ProjectId'
            """).SingleAsync(Ct);
        Assert.Equal(0, remainingDefaults);
    }
}
```

- [ ] **Step 9: Run the new integration tests**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectIsolationTests" --filter-class "*AddProjectsMigrationTests"`
Expected: PASS (8 tests). If the migration fails on `Documents` (temporal table), read the SQL Server error: adding a `NOT NULL` column with a default to a system-versioned table is supported, but a hand-written statement that touches the history table directly is not — keep EF's generated `AddColumn` for `Documents` unchanged except for the default value.

- [ ] **Step 10: Run the whole Data test surface**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj` then `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`
Expected: both PASS.

- [ ] **Step 11: Commit**

```bash
git add src/DocPro.Data/Migrations tests/DocPro.Data.Tests tests/DocPro.Data.IntegrationTests
git commit -m "Add AddProjects migration and project isolation tests

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 3: Current project context and the scoped context factory

**Files:**
- Create: `src/DocPro.Data/Projects/IProjectContext.cs`, `src/DocPro.Data/Projects/ProjectContext.cs`, `src/DocPro.Data/Projects/ProjectScopedDbContextFactory.cs`, `src/DocPro.Data/Projects/DocProDataServiceCollectionExtensions.cs`
- Modify: `src/DocPro.Web/Program.cs` (the `AddDbContextFactory` / scoped `DocProDbContext` registrations)
- Test: `tests/DocPro.Data.Tests/ProjectScopedDbContextFactoryTests.cs`

**Interfaces:**
- Consumes: `DocProDbContext.CurrentProjectId` (Task 1).
- Produces:
  - `IProjectContext { int? ProjectId { get; } void Set(int projectId); }` — scoped (per circuit in Blazor, per request over HTTP, per worker scope).
  - `ProjectScopedDbContextFactory : IDbContextFactory<DocProDbContext>` — scoped.
  - `IServiceCollection.AddDocProDbContext(Action<DbContextOptionsBuilder> configure) : IServiceCollection` — registers options, `IProjectContext`, the scoped factory as `IDbContextFactory<DocProDbContext>`, and a scoped `DocProDbContext` built from it.

- [ ] **Step 1: Write the failing tests**

Create `tests/DocPro.Data.Tests/ProjectScopedDbContextFactoryTests.cs`:

```csharp
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Tests;

/// <summary>
/// The one place the current project crosses from DI into EF (spec §4.1): every context a scope
/// creates — through the factory or as the scoped DbContext Identity uses — carries that scope's
/// project, and two scopes never share one.
/// </summary>
public sealed class ProjectScopedDbContextFactoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ServiceProvider BuildServices() =>
        new ServiceCollection()
            .AddDocProDbContext(o => o.UseSqlServer("Server=unused;Database=unused"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    [Fact]
    public async Task Contexts_carry_the_project_of_their_scope()
    {
        await using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(7);

        await using var created = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Equal(7, created.CurrentProjectId);
        Assert.Equal(7, scope.ServiceProvider.GetRequiredService<DocProDbContext>().CurrentProjectId);
    }

    [Fact]
    public async Task A_scope_without_a_project_creates_contexts_without_one()
    {
        await using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();

        await using var created = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Null(created.CurrentProjectId);
    }

    [Fact]
    public async Task Two_scopes_keep_their_own_project()
    {
        await using var services = BuildServices();
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        first.ServiceProvider.GetRequiredService<IProjectContext>().Set(1);
        second.ServiceProvider.GetRequiredService<IProjectContext>().Set(2);

        await using var a = await first.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);
        await using var b = await second.ServiceProvider.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContextAsync(Ct);

        Assert.Equal((1, 2), (a.CurrentProjectId, b.CurrentProjectId));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*ProjectScopedDbContextFactoryTests"`
Expected: build FAILS — `AddDocProDbContext`, `IProjectContext` do not exist.

- [ ] **Step 3: Implement**

Create `src/DocPro.Data/Projects/IProjectContext.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// The project the current scope works in (spec §4.1). Scoped: one per Blazor circuit (so per
/// browser tab), one per HTTP request, one per worker iteration. Set by <c>ProjectPageBase</c>,
/// the <c>/files</c> endpoint and the workers — never inferred.
/// </summary>
public interface IProjectContext
{
    /// <summary>Null until <see cref="Set"/> is called; contexts created meanwhile see no project data.</summary>
    int? ProjectId { get; }

    /// <summary>
    /// Switches the scope to <paramref name="projectId"/>. Callable more than once: one circuit can
    /// navigate from one project's pages to another's. Contexts already created keep the project
    /// they were created with.
    /// </summary>
    void Set(int projectId);
}
```

Create `src/DocPro.Data/Projects/ProjectContext.cs`:

```csharp
namespace DocPro.Data.Projects;

public sealed class ProjectContext : IProjectContext
{
    public int? ProjectId { get; private set; }

    public void Set(int projectId) => ProjectId = projectId;
}
```

Create `src/DocPro.Data/Projects/ProjectScopedDbContextFactory.cs`:

```csharp
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

/// <summary>
/// What every data service gets when it asks for <see cref="IDbContextFactory{DocProDbContext}"/>.
/// Scoped, so it can read the scope's <see cref="IProjectContext"/>; the project is copied into
/// the context at creation, which pins each operation to the project it started in.
/// </summary>
public sealed class ProjectScopedDbContextFactory(
    DbContextOptions<DocProDbContext> options,
    IProjectContext projectContext) : IDbContextFactory<DocProDbContext>
{
    public DocProDbContext CreateDbContext() => new(options) { CurrentProjectId = projectContext.ProjectId };
}
```

Create `src/DocPro.Data/Projects/DocProDataServiceCollectionExtensions.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DocPro.Data.Projects;

public static class DocProDataServiceCollectionExtensions
{
    /// <summary>
    /// <c>AddDbContextFactory</c> for its options plumbing, then its singleton factory swapped for
    /// <see cref="ProjectScopedDbContextFactory"/>. A factory rather than AddDbContext for the
    /// reason Program.cs has always given: a circuit-scoped DbContext is shared by every component
    /// on the page. The scoped DbContext kept here is for Identity's stores, Data Protection key
    /// persistence and the startup migration, none of which touch project data.
    /// </summary>
    public static IServiceCollection AddDocProDbContext(this IServiceCollection services, Action<DbContextOptionsBuilder> configure)
    {
        services.AddDbContextFactory<DocProDbContext>(configure);
        services.Replace(ServiceDescriptor.Scoped<IDbContextFactory<DocProDbContext>, ProjectScopedDbContextFactory>());
        services.AddScoped<IProjectContext, ProjectContext>();
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContext());
        return services;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*ProjectScopedDbContextFactoryTests"`
Expected: PASS (3 tests).

- [ ] **Step 5: Use it in `Program.cs`**

In `src/DocPro.Web/Program.cs` replace:

```csharp
builder.Services.AddDbContextFactory<DocProDbContext>(options =>
    options.UseSqlServer(connectionString));

// Identity's EF stores, Data Protection key persistence and the startup migration resolve
// DocProDbContext directly, so keep a scoped registration backed by the same factory.
builder.Services.AddScoped<DocProDbContext>(sp =>
    sp.GetRequiredService<IDbContextFactory<DocProDbContext>>().CreateDbContext());
```

with:

```csharp
// Project-scoped: every context carries the scope's IProjectContext (spec §4.1). The scoped
// DocProDbContext it also registers serves Identity, Data Protection and the startup migration.
builder.Services.AddDocProDbContext(options => options.UseSqlServer(connectionString));
```

Add `using DocPro.Data.Projects;` at the top. Keep the comment block above it that explains why a factory is used.

- [ ] **Step 6: Build the web project**

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj`
Expected: Build succeeded with no new warnings (CI builds set `ContinuousIntegrationBuild=true`, which turns warnings into errors).

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Data/Projects src/DocPro.Web/Program.cs tests/DocPro.Data.Tests/ProjectScopedDbContextFactoryTests.cs
git commit -m "Add IProjectContext and the project-scoped context factory

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Per-project settings and the resolvers that read them

**Files:**
- Create: `src/DocPro.Data/Projects/IProjectSettingsService.cs`, `src/DocPro.Data/Projects/ProjectSettingsService.cs`, `src/DocPro.Data/Storage/StorageNotConfiguredException.cs`
- Modify: `src/DocPro.Data/Settings/InstanceSettingsService.cs` (expose the protection purpose)
- Modify (constructor parameter type `IInstanceSettingsService` → `IProjectSettingsService`): `src/DocPro.Data/Storage/DocumentStorageResolver.cs`, `src/DocPro.Data/Storage/DocumentFileContentReader.cs`, `src/DocPro.Data/Publishing/PublishingTargetResolver.cs`, `src/DocPro.Data/Publishing/MediaIngestSnapshotBuilder.cs`, `src/DocPro.Data/Publishing/PublishingSchemaImportService.cs`, `src/DocPro.Data/Metadata/BasicFieldLayoutService.cs`
- Modify (`@inject`/`GetRequiredService` type swap): `src/DocPro.Web/Components/Pages/Admin/AppSettings.razor`, `.../Admin/PublishingSettings.razor`, `.../Documents/DocumentEntry.razor`, `.../Pages/Home.razor`, `.../Layout/NavMenu.razor`
- Modify: `src/DocPro.Web/Program.cs`
- Modify tests: `tests/DocPro.Data.Tests/DocumentFileContentReaderTests.cs:16`, `tests/DocPro.Data.IntegrationTests/PublishingSchemaImportServiceTests.cs:37`, `tests/DocPro.Data.IntegrationTests/TestDatabase.cs`
- Test: `tests/DocPro.Data.IntegrationTests/ProjectSettingsServiceTests.cs`, `tests/DocPro.Data.Tests/DocumentStorageResolverTests.cs`

**Interfaces:**
- Consumes: `IDbContextFactory<DocProDbContext>` (project-scoped, Task 3), `ProjectSetting` (Task 1).
- Produces:
  - `IProjectSettingsService { Task<string?> GetAsync(string section, string key, CancellationToken ct = default); Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken ct = default); }` — reads/writes the **current** project's settings.
  - `StorageNotConfiguredException : InvalidOperationException` — thrown by `DocumentStorageResolver.GetActiveAsync` when the project has no `Storage:Provider`.
  - `InstanceSettingsService.ProtectionPurpose = "DocPro.InstanceSetting.v1"` (internal const).
  - `TestDatabase.ForProject(int projectId) : IDbContextFactory<DocProDbContext>`.

- [ ] **Step 1: Add the per-project factory helper to the test fixture**

In `tests/DocPro.Data.IntegrationTests/TestDatabase.cs` add, inside the class:

```csharp
    /// <summary>A factory pinned to <paramref name="projectId"/> — what a service sees inside that project.</summary>
    public IDbContextFactory<DocProDbContext> ForProject(int projectId) => new PinnedFactory(this, projectId);

    private sealed class PinnedFactory(TestDatabase database, int projectId) : IDbContextFactory<DocProDbContext>
    {
        public DocProDbContext CreateDbContext() => database.CreateDbContext(projectId);
    }
```

- [ ] **Step 2: Write the failing integration tests**

Create `tests/DocPro.Data.IntegrationTests/ProjectSettingsServiceTests.cs`:

```csharp
using DocPro.Data.Projects;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §3.2: each project keeps its own connection settings, secrets protected the same way as before.</summary>
public sealed class ProjectSettingsServiceTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private readonly EphemeralDataProtectionProvider _protection = new();
    private TestDatabase _database = null!;
    private int _other;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ProjectSettingsServiceTests));
        _other = await _database.AddProjectAsync("other");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private ProjectSettingsService ServiceFor(int projectId) => new(_database.ForProject(projectId), _protection);

    [Fact]
    public async Task A_projects_settings_are_not_seen_by_another_project()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Omeka", "BaseUrl", "https://a.example", isSecret: false, Ct);

        Assert.Null(await ServiceFor(_other).GetAsync("Omeka", "BaseUrl", Ct));
        Assert.Equal("https://a.example", await ServiceFor(_database.ProjectId).GetAsync("Omeka", "BaseUrl", Ct));
    }

    [Fact]
    public async Task The_same_key_holds_a_different_value_in_each_project()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Storage", "Provider", "Ftps", isSecret: false, Ct);
        await ServiceFor(_other).SetAsync("Storage", "Provider", "LocalDisk", isSecret: false, Ct);

        Assert.Equal("Ftps", await ServiceFor(_database.ProjectId).GetAsync("Storage", "Provider", Ct));
        Assert.Equal("LocalDisk", await ServiceFor(_other).GetAsync("Storage", "Provider", Ct));
    }

    [Fact]
    public async Task Secrets_are_protected_at_rest_and_read_back_in_clear()
    {
        await ServiceFor(_database.ProjectId).SetAsync("Omeka", "KeyCredential", "s3cret", isSecret: true, Ct);

        await using var db = _database.CreateDbContext();
        var stored = await db.ProjectSettings.SingleAsync(Ct);
        Assert.NotEqual("s3cret", stored.Value);
        Assert.Equal("s3cret", await ServiceFor(_database.ProjectId).GetAsync("Omeka", "KeyCredential", Ct));
    }

    [Fact]
    public async Task Setting_a_key_again_overwrites_it()
    {
        var service = ServiceFor(_database.ProjectId);
        await service.SetAsync("Storage", "RootPath", @"D:\scans", isSecret: false, Ct);
        await service.SetAsync("Storage", "RootPath", @"E:\scans", isSecret: false, Ct);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.ProjectSettings.CountAsync(Ct));
        Assert.Equal(@"E:\scans", await service.GetAsync("Storage", "RootPath", Ct));
    }
}
```

Create `tests/DocPro.Data.Tests/DocumentStorageResolverTests.cs`:

```csharp
using DocPro.Data.Projects;
using DocPro.Data.Storage;
using NSubstitute;

namespace DocPro.Data.Tests;

public sealed class DocumentStorageResolverTests
{
    [Fact]
    public async Task A_project_without_storage_says_so_with_its_own_exception()
    {
        var settings = Substitute.For<IProjectSettingsService>();
        settings.GetAsync("Storage", "Provider", Arg.Any<CancellationToken>()).Returns((string?)null);

        await Assert.ThrowsAsync<StorageNotConfiguredException>(
            () => new DocumentStorageResolver(settings).GetActiveAsync(TestContext.Current.CancellationToken));
    }
}
```

- [ ] **Step 3: Run them to verify they fail**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*DocumentStorageResolverTests"`
Expected: build FAILS — `IProjectSettingsService`, `StorageNotConfiguredException` do not exist.

- [ ] **Step 4: Implement the service and the exception**

In `src/DocPro.Data/Settings/InstanceSettingsService.cs` add a constant and use it:

```csharp
    /// <summary>Shared with <c>ProjectSettingsService</c>: the AddProjects migration moved existing secrets across as ciphertext.</summary>
    internal const string ProtectionPurpose = "DocPro.InstanceSetting.v1";

    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);
```

(replacing the existing `_protector` field initialiser).

Create `src/DocPro.Data/Projects/IProjectSettingsService.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// Reads and writes the current project's <see cref="ProjectSetting"/> rows (Omeka, storage, basic
/// field layout), transparently protecting secrets. "Current" is the scope's <see cref="IProjectContext"/>.
/// </summary>
public interface IProjectSettingsService
{
    /// <summary>Returns the value, unprotected if it was stored as a secret, or null if not set.</summary>
    Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default);

    /// <summary>Creates or updates a setting, protecting <paramref name="value"/> at rest when <paramref name="isSecret"/> is true.</summary>
    Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default);
}
```

Create `src/DocPro.Data/Projects/ProjectSettingsService.cs`:

```csharp
using DocPro.Data.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectSettingsService(
    IDbContextFactory<DocProDbContext> dbFactory,
    IDataProtectionProvider dataProtectionProvider)
    : IProjectSettingsService
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(InstanceSettingsService.ProtectionPurpose);

    public async Task<string?> GetAsync(string section, string key, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var setting = await db.ProjectSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        return setting is null ? null : setting.IsSecret ? _protector.Unprotect(setting.Value) : setting.Value;
    }

    public async Task SetAsync(string section, string key, string value, bool isSecret, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var storedValue = isSecret ? _protector.Protect(value) : value;

        var setting = await db.ProjectSettings
            .SingleOrDefaultAsync(s => s.Section == section && s.Key == key, cancellationToken);

        if (setting is null)
        {
            // ProjectId is stamped by DocProDbContext from the context's current project.
            db.ProjectSettings.Add(new ProjectSetting { Section = section, Key = key, Value = storedValue, IsSecret = isSecret });
        }
        else
        {
            setting.Value = storedValue;
            setting.IsSecret = isSecret;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
```

Create `src/DocPro.Data/Storage/StorageNotConfiguredException.cs`:

```csharp
namespace DocPro.Data.Storage;

/// <summary>
/// The current project has no storage provider yet (spec §7) — a setup step, not a fault, so the
/// entry screen shows a message and, for administrators, a link to the project's storage page.
/// </summary>
public sealed class StorageNotConfiguredException : InvalidOperationException
{
    public StorageNotConfiguredException()
        : base("Storage is not configured for this project yet.")
    {
    }

    public StorageNotConfiguredException(string message)
        : base(message)
    {
    }

    public StorageNotConfiguredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
```

- [ ] **Step 5: Switch the six consumers**

In each file below change the constructor parameter `IInstanceSettingsService settings` to `IProjectSettingsService settings`, replace `using DocPro.Data.Settings;` with `using DocPro.Data.Projects;` (keep `DocPro.Data.Settings` if the file still uses something else from it), and update the class `<summary>` text "from `InstanceSetting`" → "from the current project's settings":

- `src/DocPro.Data/Storage/DocumentStorageResolver.cs` — additionally replace

```csharp
            null or "" => throw new InvalidOperationException(
                "Storage is not configured yet — set 'Storage:Provider' via InstanceSetting."),
```

with

```csharp
            null or "" => throw new StorageNotConfiguredException(),
```

- `src/DocPro.Data/Storage/DocumentFileContentReader.cs`
- `src/DocPro.Data/Publishing/PublishingTargetResolver.cs`
- `src/DocPro.Data/Publishing/MediaIngestSnapshotBuilder.cs`
- `src/DocPro.Data/Publishing/PublishingSchemaImportService.cs`
- `src/DocPro.Data/Metadata/BasicFieldLayoutService.cs`

Also update `IDocumentStorageResolver`'s and `IPublishingTargetResolver`'s `<summary>` from "from `InstanceSetting`" to "from the current project's settings".

`ShortcutService` stays on `IInstanceSettingsService` — shortcuts are global (spec §3.2).

- [ ] **Step 6: Switch the five Razor consumers**

- `AppSettings.razor`, `PublishingSettings.razor`, `DocumentEntry.razor`: change `@inject IInstanceSettingsService InstanceSettingsService` to `@inject IProjectSettingsService ProjectSettings`, search-replace `InstanceSettingsService.` → `ProjectSettings.` in the file, and change `@using DocPro.Data.Settings` to `@using DocPro.Data.Projects`.
- `Home.razor`: `@inject IInstanceSettingsService InstanceSettings` → `@inject IProjectSettingsService ProjectSettings`, `InstanceSettings.GetAsync` → `ProjectSettings.GetAsync`, `@using DocPro.Data.Settings` → `@using DocPro.Data.Projects`. (Home is rewritten in Task 12; this only keeps it compiling.)
- `NavMenu.razor`: `GetRequiredService<IInstanceSettingsService>()` → `GetRequiredService<IProjectSettingsService>()`, `@using DocPro.Data.Settings` → `@using DocPro.Data.Projects`. (Rewritten in Task 12.)

- [ ] **Step 7: Register the service**

In `src/DocPro.Web/Program.cs`, directly after `builder.Services.AddScoped<IInstanceSettingsService, InstanceSettingsService>();` add:

```csharp
builder.Services.AddScoped<IProjectSettingsService, ProjectSettingsService>();
```

- [ ] **Step 8: Update the two tests that substitute the old interface**

- `tests/DocPro.Data.Tests/DocumentFileContentReaderTests.cs:16`: `Substitute.For<IInstanceSettingsService>()` → `Substitute.For<IProjectSettingsService>()`, field type likewise, `using DocPro.Data.Settings;` → `using DocPro.Data.Projects;`.
- `tests/DocPro.Data.IntegrationTests/PublishingSchemaImportServiceTests.cs:37`: same change.

- [ ] **Step 9: Run the tests**

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj` then `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj`
Expected: both PASS (including the 4 new `ProjectSettingsServiceTests` and the new resolver test).

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj`
Expected: Build succeeded.

- [ ] **Step 10: Commit**

```bash
git add src tests
git commit -m "Move Omeka, storage and field-layout settings into ProjectSettings

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Background workers visit each active project

**Files:**
- Create: `src/DocPro.Data/Projects/ProjectScopes.cs`
- Modify: `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs`, `src/DocPro.Data/Publishing/ReconciliationWorker.cs`
- Modify: `tests/DocPro.Data.IntegrationTests/Catalogue.cs`, `tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs`
- Test: `tests/DocPro.Data.IntegrationTests/ReconciliationWorkerTests.cs`

**Interfaces:**
- Consumes: `IProjectContext` (Task 3), `TestDatabase.CreateDbContext(int?)`, `TestDatabase.AddProjectAsync` (Task 2).
- Produces:
  - `ProjectScopes.ListActiveAsync(IServiceScopeFactory scopeFactory, CancellationToken ct) : Task<IReadOnlyList<ActiveProject>>`
  - `IServiceScopeFactory.CreateProjectScope(int projectId) : AsyncServiceScope` (extension)
  - `ActiveProject(int Id, string Slug)` record
  - `ReconciliationWorker.RunIfDueAsync(CancellationToken)` becomes `internal` (for tests).
  - `Catalogue.SeedAsync(TestDatabase database, int? projectId = null)`.

- [ ] **Step 1: Let the test catalogue seed any project**

In `tests/DocPro.Data.IntegrationTests/Catalogue.cs` change the signature and first line of `SeedAsync`:

```csharp
    public static async Task<Catalogue> SeedAsync(TestDatabase database, int? projectId = null)
    {
        await using var db = database.CreateDbContext(projectId ?? database.ProjectId);
```

- [ ] **Step 2: Rewire the outbox worker test's services and add the multi-project tests**

In `tests/DocPro.Data.IntegrationTests/PublishingOutboxWorkerTests.cs`:

(a) Add fields next to the existing substitutes:

```csharp
    private readonly IPublishingTargetResolver _otherResolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IPublishingTarget _otherTarget = Substitute.For<IPublishingTarget>();
    private int _otherProject;
```

(b) In `InitializeAsync`, before building `_services`, add:

```csharp
        _otherProject = await _database.AddProjectAsync("other");
        _otherResolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_otherTarget);
```

and replace the `_services = new ServiceCollection()…` block with:

```csharp
        // What the worker resolves per project, registered the way Program.cs registers it: the
        // context and the resolver both follow the scope's IProjectContext.
        _services = new ServiceCollection()
            .AddScoped<IProjectContext, ProjectContext>()
            .AddScoped(sp => _database.CreateDbContext(sp.GetRequiredService<IProjectContext>().ProjectId))
            .AddScoped(sp => sp.GetRequiredService<IProjectContext>().ProjectId == _database.ProjectId ? _resolver : _otherResolver)
            .AddSingleton(_snapshots)
            .AddSingleton(_media)
            .BuildServiceProvider();
```

(c) Change the bare `IgnoreQueryFilters()` in `RecordAsync` to `IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName])`.

(d) Add `using DocPro.Data.Projects;` and `using NSubstitute.ExceptionExtensions;`.

(e) Add these tests and helpers to the class:

```csharp
    /// <summary>Spec §5.4: one project's broken target is that project's problem.</summary>
    [Fact]
    public async Task A_failing_project_does_not_hold_up_the_next()
    {
        _resolver.GetActiveAsync(Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("broken settings"));
        _otherTarget.PublishAsync(Snapshot, Arg.Any<CancellationToken>()).Returns(new PublishResult(true, "88", null, []));
        var otherCatalogue = await Catalogue.SeedAsync(_database, _otherProject);
        var document = await AddRecordInAsync(_otherProject, otherCatalogue);
        await QueueInAsync(_otherProject, document.Id, SyncOperation.Publish);

        await TickAsync();

        Assert.Equal(SyncOutboxState.Completed, (await RowsInAsync(_otherProject)).Single().State);
    }

    [Fact]
    public async Task An_inactive_project_is_left_alone()
    {
        var inactive = await _database.AddProjectAsync("archived", isActive: false);
        var inactiveCatalogue = await Catalogue.SeedAsync(_database, inactive);
        var document = await AddRecordInAsync(inactive, inactiveCatalogue);
        await QueueInAsync(inactive, document.Id, SyncOperation.Publish);

        await TickAsync();

        var row = (await RowsInAsync(inactive)).Single();
        Assert.Equal((SyncOutboxState.Pending, 0), (row.State, row.Attempts));
    }

    /// <summary>Review focus 5: the soft-delete bypass must not also drop the project filter.</summary>
    [Fact]
    public async Task Unpublishing_a_soft_deleted_record_in_another_project_still_runs()
    {
        _otherTarget.UnpublishAsync("88", Arg.Any<CancellationToken>()).Returns(new UnpublishResult(true, null));
        var otherCatalogue = await Catalogue.SeedAsync(_database, _otherProject);
        var document = await AddRecordInAsync(_otherProject, otherCatalogue, d =>
        {
            d.RecordSyncOutcome("88", SyncState.Synced, "hash", Start);
            d.SoftDelete(Start);
        });
        await QueueInAsync(_otherProject, document.Id, SyncOperation.Unpublish);

        await TickAsync();

        Assert.Equal(SyncOutboxState.Completed, (await RowsInAsync(_otherProject)).Single().State);
        await _otherTarget.Received(1).UnpublishAsync("88", Arg.Any<CancellationToken>());
    }

    private async Task<Document> AddRecordInAsync(int projectId, Catalogue catalogue, Action<Document>? arrange = null)
    {
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", catalogue.Classification, catalogue.ImportedTemplateId);
        document.RecordCreation(Start, "cataloguer");
        document.MarkSyncPending();
        arrange?.Invoke(document);

        await using var db = _database.CreateDbContext(projectId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private async Task QueueInAsync(int projectId, int documentId, SyncOperation operation)
    {
        await using var db = _database.CreateDbContext(projectId);
        db.SyncOutboxes.Add(new SyncOutbox
        {
            DocumentId = documentId,
            Operation = operation,
            NextAttemptAt = Start,
            State = SyncOutboxState.Pending,
            CreatedAt = Start,
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<List<SyncOutbox>> RowsInAsync(int projectId)
    {
        await using var db = _database.CreateDbContext(projectId);
        return await db.SyncOutboxes.ToListAsync(Ct);
    }
```

- [ ] **Step 3: Run the outbox tests to verify the new ones fail**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*PublishingOutboxWorkerTests"`
Expected: the three new tests FAIL (the worker resolves `DocProDbContext` without setting a project, so it sees no rows in `other` and throws on the first resolver call); the existing tests also fail because the scope's project is never set. Both are fixed by Step 5.

- [ ] **Step 4: Add `ProjectScopes`**

Create `src/DocPro.Data/Projects/ProjectScopes.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Data.Projects;

/// <summary>A project a background worker visits on this tick.</summary>
public sealed record ActiveProject(int Id, string Slug);

/// <summary>
/// How background workers visit projects (spec §5.4): list the active ones, then one DI scope per
/// project with its <see cref="IProjectContext"/> set before anything in it resolves a DbContext.
/// </summary>
public static class ProjectScopes
{
    public static async Task<IReadOnlyList<ActiveProject>> ListActiveAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DocProDbContext>();

        // Projects is not project-scoped, so a context without a current project still sees every row.
        return await db.Projects
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Id)
            .Select(p => new ActiveProject(p.Id, p.Slug))
            .ToListAsync(cancellationToken);
    }

    public static AsyncServiceScope CreateProjectScope(this IServiceScopeFactory scopeFactory, int projectId)
    {
        var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(projectId);
        return scope;
    }
}
```

- [ ] **Step 5: Loop the outbox worker over projects**

In `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs`:

(a) Replace the whole `ProcessDueRowsAsync` method with:

```csharp
    /// <summary>One tick, every active project in turn. Internal so the integration tests can drive a tick directly instead of racing the timer.</summary>
    internal async Task ProcessDueRowsAsync(CancellationToken cancellationToken)
    {
        foreach (var project in await ProjectScopes.ListActiveAsync(scopeFactory, cancellationToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateProjectScope(project.Id);
                using var logScope = logger.BeginScope(new Dictionary<string, object>
                {
                    ["ProjectId"] = project.Id,
                    ["ProjectSlug"] = project.Slug,
                });

                await ProcessProjectAsync(scope.ServiceProvider, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One project's broken settings or unreachable Omeka must not starve the others.
                Log.ProjectTickFailed(logger, project.Slug, ex);
            }
        }
    }
```

(b) Add a new private method `ProcessProjectAsync(IServiceProvider services, CancellationToken cancellationToken)` whose body is the **old** `ProcessDueRowsAsync` body from the line `var db = scope.ServiceProvider.GetRequiredService<DocProDbContext>();` to the end of that method, unchanged except that every `scope.ServiceProvider` becomes `services` (the old `await using var scope = scopeFactory.CreateAsyncScope();` line is dropped).

(c) In the nested `Log` class add:

```csharp
        [LoggerMessage(Level = LogLevel.Error, Message = "Outbox tick failed for project {ProjectSlug}.")]
        public static partial void ProjectTickFailed(ILogger logger, string projectSlug, Exception exception);
```

(d) Add `using DocPro.Data.Projects;` (already present from Task 1 Step 8).

- [ ] **Step 6: Run the outbox tests to verify they pass**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*PublishingOutboxWorkerTests"`
Expected: PASS (all existing tests plus the three new ones).

- [ ] **Step 7: Write the failing reconciliation worker tests**

Create `tests/DocPro.Data.IntegrationTests/ReconciliationWorkerTests.cs`:

```csharp
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §5.4: the nightly pass runs once per active project, each with its own cursor and history.</summary>
public sealed class ReconciliationWorkerTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    // 02:00 UTC — inside the worker's window.
    private static readonly DateTimeOffset Night = new(2026, 10, 6, 2, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Night);
    private readonly List<int> _ranFor = [];
    private readonly HashSet<int> _failingProjects = [];
    private TestDatabase _database = null!;
    private ServiceProvider _services = null!;
    private ReconciliationWorker _worker = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ReconciliationWorkerTests));

        _services = new ServiceCollection()
            .AddScoped<IProjectContext, ProjectContext>()
            .AddScoped(sp => _database.CreateDbContext(sp.GetRequiredService<IProjectContext>().ProjectId))
            .AddScoped(sp =>
            {
                var projectId = sp.GetRequiredService<IProjectContext>().ProjectId!.Value;
                var reconciliation = Substitute.For<IReconciliationService>();
                reconciliation.RunAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(_ =>
                {
                    if (_failingProjects.Contains(projectId))
                        throw new HttpRequestException("Omeka unreachable");
                    _ranFor.Add(projectId);
                    return Task.FromResult<ReconciliationRun?>(null);
                });
                return reconciliation;
            })
            .BuildServiceProvider();
        _worker = new ReconciliationWorker(_services.GetRequiredService<IServiceScopeFactory>(), _clock, NullLogger<ReconciliationWorker>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        _worker.Dispose();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Each_active_project_gets_its_own_pass()
    {
        var second = await _database.AddProjectAsync("second");
        await _database.AddProjectAsync("archived", isActive: false);

        await _worker.RunIfDueAsync(Ct);

        Assert.Equal([_database.ProjectId, second], _ranFor);
    }

    [Fact]
    public async Task A_project_that_ran_recently_is_skipped_while_another_is_due()
    {
        var second = await _database.AddProjectAsync("second");
        await using (var db = _database.CreateDbContext())
        {
            db.ReconciliationRuns.Add(new ReconciliationRun { StartedAt = Night.AddHours(-1), CompletedAt = Night.AddMinutes(-50) });
            await db.SaveChangesAsync(Ct);
        }

        await _worker.RunIfDueAsync(Ct);

        Assert.Equal([second], _ranFor);
    }

    [Fact]
    public async Task A_failure_in_one_project_does_not_stop_the_next()
    {
        var second = await _database.AddProjectAsync("second");
        _failingProjects.Add(_database.ProjectId);

        await _worker.RunIfDueAsync(Ct);

        Assert.Equal([second], _ranFor);
    }
}
```

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ReconciliationWorkerTests"`
Expected: build FAILS — `RunIfDueAsync` is private.

- [ ] **Step 8: Loop the reconciliation worker over projects**

In `src/DocPro.Data/Publishing/ReconciliationWorker.cs` replace `RunIfDueAsync` with:

```csharp
    /// <summary>Internal so the integration tests can drive a pass directly instead of waiting for the window.</summary>
    internal async Task RunIfDueAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (now.Hour is < WindowStartHourUtc or >= WindowEndHourUtc)
            return;

        foreach (var project in await ProjectScopes.ListActiveAsync(scopeFactory, cancellationToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateProjectScope(project.Id);
                using var logScope = logger.BeginScope(new Dictionary<string, object>
                {
                    ["ProjectId"] = project.Id,
                    ["ProjectSlug"] = project.Slug,
                });

                await RunProjectIfDueAsync(scope.ServiceProvider, now, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.ProjectRunFailed(logger, project.Slug, ex);
            }
        }
    }

    private async Task RunProjectIfDueAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<DocProDbContext>();
        var reconciliation = services.GetRequiredService<IReconciliationService>();

        var latest = await db.ReconciliationRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (!IsDue(latest, now))
            return;

        var run = await reconciliation.RunAsync(triggeredBy: null, cancellationToken);
        if (run is not null)
            Log.RunCompleted(logger, run.CheckedCount, run.MissingCount, run.UnknownCount);
    }
```

Add to the nested `Log` class:

```csharp
        [LoggerMessage(Level = LogLevel.Error, Message = "Reconciliation run failed for project {ProjectSlug}.")]
        public static partial void ProjectRunFailed(ILogger logger, string projectSlug, Exception exception);
```

Add `using DocPro.Data.Projects;`.

- [ ] **Step 9: Run the worker tests**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ReconciliationWorkerTests" --filter-class "*PublishingOutboxWorkerTests"`
Expected: PASS.

- [ ] **Step 10: Commit**

```bash
git add src/DocPro.Data tests/DocPro.Data.IntegrationTests
git commit -m "Run the outbox and reconciliation workers once per active project

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 6: Project access, landing and slugs

**Files:**
- Create: `src/DocPro.Data/Projects/ProjectSummary.cs`, `src/DocPro.Data/Projects/IProjectAccess.cs`, `src/DocPro.Data/Projects/ProjectAccess.cs`, `src/DocPro.Data/Projects/ProjectSlug.cs`
- Modify: `src/DocPro.Web/Program.cs`
- Test: `tests/DocPro.Data.Tests/ProjectSlugTests.cs`, `tests/DocPro.Data.IntegrationTests/ProjectAccessTests.cs`

**Interfaces:**
- Consumes: `Project`, `ProjectMember`, `ApplicationUser.LastProjectId` (Task 1); `TestDatabase` (Task 2).
- Produces:
  - `ProjectSummary(int Id, string Name, string Slug, bool IsActive)` record
  - `IProjectAccess`:
    - `Task<ProjectSummary?> FindAccessibleAsync(ClaimsPrincipal user, string slug, CancellationToken ct = default)`
    - `Task<bool> CanAccessAsync(ClaimsPrincipal user, int projectId, CancellationToken ct = default)`
    - `Task<IReadOnlyList<ProjectSummary>> ListAccessibleAsync(ClaimsPrincipal user, CancellationToken ct = default)` — ordered by name
    - `Task<ProjectSummary?> GetLandingAsync(ClaimsPrincipal user, CancellationToken ct = default)`
    - `Task RememberAsync(ClaimsPrincipal user, int projectId, CancellationToken ct = default)`
  - `ProjectSlug.MaxLength = 100`, `ProjectSlug.IsValid(string? slug) : bool`, `ProjectSlug.Suggest(string? name) : string`

Access rules (spec §4.1): unauthenticated → nothing; Administrator role → every project, active or not; anyone else → projects they are a member of **and** that are active. The user id is the `ClaimTypes.NameIdentifier` claim (Identity's default `UserIdClaimType`).

- [ ] **Step 1: Write the failing slug tests**

Create `tests/DocPro.Data.Tests/ProjectSlugTests.cs`:

```csharp
using DocPro.Data.Projects;

namespace DocPro.Data.Tests;

/// <summary>
/// Spec §6.1. Names are Greek, URLs are not: the suggestion transliterates, and whatever it
/// suggests must pass the same validation an administrator's own slug has to (review focus 3).
/// </summary>
public sealed class ProjectSlugTests
{
    [Theory]
    [InlineData("Αρχείο Δήμου", "archeio-dimou")]
    [InlineData("Ιστορικό Αρχείο 1821", "istoriko-archeio-1821")]
    [InlineData("Συλλογή Ψηφιακών Τεκμηρίων", "syllogi-psifiakon-tekmirion")]
    [InlineData("Ουρανός", "ouranos")]
    [InlineData("ΑΡΧΕΙΟ ΤΥΠΟΥ", "archeio-typou")]
    [InlineData("Πάτρα — Δημοτικό Αρχείο (Β')", "patra-dimotiko-archeio-v")]
    [InlineData("  Hello, World!  ", "hello-world")]
    [InlineData("Κέντρο Ερευνών «Αθηνά»", "kentro-ereynon-athina")]
    public void Suggests_a_latin_slug_for_a_name(string name, string expected)
    {
        Assert.Equal(expected, ProjectSlug.Suggest(name));
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData(null)]
    public void A_name_with_nothing_to_keep_suggests_nothing(string? name)
    {
        Assert.Equal(string.Empty, ProjectSlug.Suggest(name));
    }

    [Fact]
    public void A_long_name_is_cut_to_a_valid_slug()
    {
        var name = string.Join(' ', Enumerable.Repeat("Αρχείο", 30));

        var slug = ProjectSlug.Suggest(name);

        Assert.InRange(slug.Length, 1, ProjectSlug.MaxLength);
        Assert.True(ProjectSlug.IsValid(slug));
    }

    [Theory]
    [InlineData("archeio-dimou", true)]
    [InlineData("a", true)]
    [InlineData("archive-2026", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("-archive", false)]
    [InlineData("archive-", false)]
    [InlineData("arch--ive", false)]
    [InlineData("Archive", false)]
    [InlineData("αρχείο", false)]
    [InlineData("arch ive", false)]
    public void Validates_slugs(string? slug, bool valid)
    {
        Assert.Equal(valid, ProjectSlug.IsValid(slug));
    }

    [Fact]
    public void A_slug_longer_than_the_limit_is_invalid()
    {
        Assert.False(ProjectSlug.IsValid(new string('a', ProjectSlug.MaxLength + 1)));
    }
}
```

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*ProjectSlugTests"`
Expected: build FAILS — `ProjectSlug` does not exist.

- [ ] **Step 2: Implement `ProjectSlug`**

Create `src/DocPro.Data/Projects/ProjectSlug.cs`:

```csharp
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DocPro.Data.Projects;

/// <summary>
/// The URL segment of a project (spec §6.1): lowercase Latin letters and digits in hyphen-separated
/// runs. Suggested from the Greek name by a simple letter-for-letter transliteration — good enough
/// for a default the administrator can edit, not an ELOT 743 implementation.
/// </summary>
public static partial class ProjectSlug
{
    public const int MaxLength = 100;

    private static readonly Dictionary<char, string> Greek = new()
    {
        ['α'] = "a", ['β'] = "v", ['γ'] = "g", ['δ'] = "d", ['ε'] = "e", ['ζ'] = "z", ['η'] = "i", ['θ'] = "th",
        ['ι'] = "i", ['κ'] = "k", ['λ'] = "l", ['μ'] = "m", ['ν'] = "n", ['ξ'] = "x", ['ο'] = "o", ['π'] = "p",
        ['ρ'] = "r", ['σ'] = "s", ['ς'] = "s", ['τ'] = "t", ['υ'] = "y", ['φ'] = "f", ['χ'] = "ch", ['ψ'] = "ps",
        ['ω'] = "o",
    };

    public static bool IsValid(string? slug) =>
        slug is { Length: > 0 and <= MaxLength } && ValidSlug().IsMatch(slug);

    /// <summary>A valid slug for <paramref name="name"/>, or empty when nothing in it survives transliteration.</summary>
    public static string Suggest(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // FormD splits accented letters into letter + combining mark, so "ή" becomes "η" + U+0301
        // and the mark can simply be dropped.
        var decomposed = name.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var latin = new StringBuilder(decomposed.Length);

        for (var i = 0; i < decomposed.Length; i++)
        {
            var c = decomposed[i];
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            // "ου" is one sound, written "ou"; letter by letter it would come out "oy".
            if (c == 'ο' && i + 1 < decomposed.Length && decomposed[i + 1] == 'υ')
            {
                latin.Append("ou");
                i++;
                continue;
            }

            latin.Append(c switch
            {
                >= 'a' and <= 'z' or >= '0' and <= '9' => c.ToString(),
                _ when Greek.TryGetValue(c, out var mapped) => mapped,
                _ => "-",
            });
        }

        var slug = NonSlugRun().Replace(latin.ToString(), "-").Trim('-');
        return slug.Length <= MaxLength ? slug : slug[..MaxLength].TrimEnd('-');
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex ValidSlug();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugRun();
}
```

Run: `dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj --filter-class "*ProjectSlugTests"`
Expected: PASS.

- [ ] **Step 3: Write the failing access tests**

Create `tests/DocPro.Data.IntegrationTests/ProjectAccessTests.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §1.1/§4.1: who may open which project, where a sign-in lands, and how fast access goes away.</summary>
public sealed class ProjectAccessTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private ProjectAccess _access = null!;
    private int _alpha;
    private int _beta;
    private int _archived;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ProjectAccessTests));
        _alpha = _database.ProjectId;
        _beta = await _database.AddProjectAsync("beta");
        _archived = await _database.AddProjectAsync("archived", isActive: false);
        _access = new ProjectAccess(_database);

        await using var db = _database.CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "cat", UserName = "cat@example.org" },
            new ApplicationUser { Id = "admin", UserName = "admin@example.org" },
            new ApplicationUser { Id = "nobody", UserName = "nobody@example.org" });
        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = _alpha, UserId = "cat" },
            new ProjectMember { ProjectId = _archived, UserId = "cat" });
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static ClaimsPrincipal User(string id, string role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "test"));

    private static readonly ClaimsPrincipal Cataloguer = User("cat", DocProRoles.Cataloguer);
    private static readonly ClaimsPrincipal Administrator = User("admin", DocProRoles.Administrator);

    [Fact]
    public async Task An_administrator_can_open_every_project_including_inactive_ones()
    {
        var projects = await _access.ListAccessibleAsync(Administrator, Ct);

        Assert.Equal(3, projects.Count);
        Assert.True(await _access.CanAccessAsync(Administrator, _archived, Ct));
    }

    [Fact]
    public async Task A_cataloguer_sees_only_active_projects_they_belong_to()
    {
        var projects = await _access.ListAccessibleAsync(Cataloguer, Ct);

        Assert.Equal([_alpha], projects.Select(p => p.Id));
        Assert.False(await _access.CanAccessAsync(Cataloguer, _beta, Ct));
        Assert.False(await _access.CanAccessAsync(Cataloguer, _archived, Ct));
        Assert.Null(await _access.FindAccessibleAsync(Cataloguer, "beta", Ct));
        Assert.Equal(_alpha, (await _access.FindAccessibleAsync(Cataloguer, "default", Ct))?.Id);
    }

    [Fact]
    public async Task A_signed_out_visitor_sees_nothing()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.Empty(await _access.ListAccessibleAsync(anonymous, Ct));
        Assert.False(await _access.CanAccessAsync(anonymous, _alpha, Ct));
    }

    /// <summary>Review focus 1: no caching — the next check after removal already says no.</summary>
    [Fact]
    public async Task Removing_a_member_revokes_access_immediately()
    {
        Assert.True(await _access.CanAccessAsync(Cataloguer, _alpha, Ct));

        await using (var db = _database.CreateDbContext())
        {
            await db.ProjectMembers.Where(m => m.UserId == "cat" && m.ProjectId == _alpha).ExecuteDeleteAsync(Ct);
        }

        Assert.False(await _access.CanAccessAsync(Cataloguer, _alpha, Ct));
    }

    [Fact]
    public async Task Landing_goes_straight_into_a_users_only_project()
    {
        Assert.Equal(_alpha, (await _access.GetLandingAsync(Cataloguer, Ct))?.Id);
    }

    [Fact]
    public async Task Landing_returns_the_last_project_when_there_are_several()
    {
        await _access.RememberAsync(Administrator, _beta, Ct);

        Assert.Equal(_beta, (await _access.GetLandingAsync(Administrator, Ct))?.Id);
    }

    [Fact]
    public async Task Landing_shows_the_picker_when_there_are_several_and_no_last_project()
    {
        Assert.Null(await _access.GetLandingAsync(Administrator, Ct));
    }

    /// <summary>Review focus 2: a remembered project the user has since lost must not be landed in.</summary>
    [Fact]
    public async Task Landing_ignores_a_last_project_that_is_no_longer_accessible()
    {
        // Two active projects besides the one about to be lost, so the single-project shortcut
        // cannot hide a wrong answer: the only correct landing is "none — show the picker".
        var gamma = await _database.AddProjectAsync("gamma");
        await using (var db = _database.CreateDbContext())
        {
            db.ProjectMembers.AddRange(
                new ProjectMember { ProjectId = _beta, UserId = "cat" },
                new ProjectMember { ProjectId = gamma, UserId = "cat" });
            await db.SaveChangesAsync(Ct);
        }

        await _access.RememberAsync(Cataloguer, _beta, Ct);

        await using (var db = _database.CreateDbContext())
        {
            await db.ProjectMembers.Where(m => m.UserId == "cat" && m.ProjectId == _beta).ExecuteDeleteAsync(Ct);
        }

        Assert.Null(await _access.GetLandingAsync(Cataloguer, Ct));
    }

    [Fact]
    public async Task Remember_records_the_last_project_on_the_user()
    {
        await _access.RememberAsync(Cataloguer, _alpha, Ct);

        await using var db = _database.CreateDbContext();
        Assert.Equal(_alpha, await db.Users.Where(u => u.Id == "cat").Select(u => u.LastProjectId).SingleAsync(Ct));
    }
}
```


Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectAccessTests"`
Expected: build FAILS — `ProjectAccess` does not exist.

- [ ] **Step 4: Implement `ProjectSummary`, `IProjectAccess`, `ProjectAccess`**

Create `src/DocPro.Data/Projects/ProjectSummary.cs`:

```csharp
namespace DocPro.Data.Projects;

public sealed record ProjectSummary(int Id, string Name, string Slug, bool IsActive);
```

Create `src/DocPro.Data/Projects/IProjectAccess.cs`:

```csharp
using System.Security.Claims;

namespace DocPro.Data.Projects;

/// <summary>
/// Who may open which project (spec §4.1): an Administrator any project, active or not; anyone
/// else only active projects they are a member of. Checked on every navigation, never cached, so a
/// removed member loses access at their next click.
/// </summary>
public interface IProjectAccess
{
    Task<ProjectSummary?> FindAccessibleAsync(ClaimsPrincipal user, string slug, CancellationToken cancellationToken = default);

    Task<bool> CanAccessAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default);

    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<ProjectSummary>> ListAccessibleAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where signing in should land (spec §5.6): the only active accessible project, else the last
    /// one opened if still accessible and active, else null — show the picker.
    /// </summary>
    Task<ProjectSummary?> GetLandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>Records <paramref name="projectId"/> as the user's last project. No-op when it already is.</summary>
    Task RememberAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default);
}
```

Create `src/DocPro.Data/Projects/ProjectAccess.cs`:

```csharp
using System.Linq.Expressions;
using System.Security.Claims;
using DocPro.Data.Identity;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectAccess(IDbContextFactory<DocProDbContext> dbFactory) : IProjectAccess
{
    private static readonly Expression<Func<Project, ProjectSummary>> ToSummary =
        p => new ProjectSummary(p.Id, p.Name, p.Slug, p.IsActive);

    public async Task<ProjectSummary?> FindAccessibleAsync(ClaimsPrincipal user, string slug, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).Where(p => p.Slug == slug).Select(ToSummary).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> CanAccessAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).AnyAsync(p => p.Id == projectId, cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectSummary>> ListAccessibleAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Accessible(db, user).OrderBy(p => p.Name).Select(ToSummary).ToListAsync(cancellationToken);
    }

    public async Task<ProjectSummary?> GetLandingAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        var active = (await ListAccessibleAsync(user, cancellationToken)).Where(p => p.IsActive).ToList();
        if (active.Count == 1)
        {
            return active[0];
        }

        if (UserId(user) is not { } userId)
        {
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var lastProjectId = await db.Users.Where(u => u.Id == userId).Select(u => u.LastProjectId).SingleOrDefaultAsync(cancellationToken);
        return active.FirstOrDefault(p => p.Id == lastProjectId);
    }

    public async Task RememberAsync(ClaimsPrincipal user, int projectId, CancellationToken cancellationToken = default)
    {
        if (UserId(user) is not { } userId)
        {
            return;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Users
            .Where(u => u.Id == userId && u.LastProjectId != projectId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastProjectId, (int?)projectId), cancellationToken);
    }

    /// <summary>Projects and ProjectMembers are not project-scoped, so this works from a context with no current project.</summary>
    private static IQueryable<Project> Accessible(DocProDbContext db, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return db.Projects.Where(_ => false);
        }

        if (user.IsInRole(DocProRoles.Administrator))
        {
            return db.Projects;
        }

        if (UserId(user) is not { } userId)
        {
            return db.Projects.Where(_ => false);
        }

        return db.Projects.Where(p => p.IsActive && db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.UserId == userId));
    }

    private static string? UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier);
}
```

- [ ] **Step 5: Run the access tests**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectAccessTests"`
Expected: PASS (9 tests).

- [ ] **Step 6: Register**

In `src/DocPro.Web/Program.cs` after the `IProjectSettingsService` registration add:

```csharp
builder.Services.AddScoped<IProjectAccess, ProjectAccess>();
```

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Data/Projects src/DocPro.Web/Program.cs tests
git commit -m "Add project access rules, landing, last project and slug suggestion

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 7: Project administration and statistics services

**Files:**
- Create: `src/DocPro.Data/Projects/ProjectOverview.cs`, `ProjectAdministrationError.cs`, `ProjectAdministrationResult.cs`, `IProjectAdministrationService.cs`, `ProjectAdministrationService.cs`, `ProjectStatistics.cs`, `IProjectStatisticsService.cs`, `ProjectStatisticsService.cs`
- Modify: `src/DocPro.Web/Program.cs`
- Test: `tests/DocPro.Data.IntegrationTests/ProjectAdministrationServiceTests.cs`

**Interfaces:**
- Consumes: `ProjectSlug` (Task 6), `TestDatabase`, `Catalogue.SeedAsync(db, projectId)` (Tasks 2, 5).
- Produces:
  - `enum ProjectAdministrationError { None, NameRequired, SlugInvalid, SlugTaken, NotFound }`
  - `ProjectAdministrationResult(ProjectAdministrationError Error, int? ProjectId = null)` with `bool Succeeded`, `static Success(int? projectId = null)`, `static Failure(ProjectAdministrationError error)`
  - `ProjectOverview(int Id, string Name, string Slug, bool IsActive, int MemberCount, int DocumentCount, bool StorageConfigured, bool PublishingEnabled, bool SchemaImported)`
  - `IProjectAdministrationService`:
    - `Task<IReadOnlyList<ProjectOverview>> ListAsync(CancellationToken ct = default)` — ordered by name
    - `Task<ProjectAdministrationResult> CreateAsync(string name, string slug, string? createdBy, CancellationToken ct = default)`
    - `Task<ProjectAdministrationResult> RenameAsync(int projectId, string name, CancellationToken ct = default)`
    - `Task<ProjectAdministrationResult> SetActiveAsync(int projectId, bool isActive, CancellationToken ct = default)`
    - `Task<IReadOnlyList<string>> GetMemberIdsAsync(int projectId, CancellationToken ct = default)`
    - `Task SetMembersAsync(int projectId, IReadOnlyCollection<string> userIds, CancellationToken ct = default)`
    - `Task<IReadOnlyList<int>> GetProjectIdsOfUserAsync(string userId, CancellationToken ct = default)`
    - `Task SetProjectsOfUserAsync(string userId, IReadOnlyCollection<int> projectIds, CancellationToken ct = default)`
    - `Task<IReadOnlyDictionary<string, IReadOnlyList<int>>> GetMembershipsByUserAsync(CancellationToken ct = default)` — every user with at least one membership; used by the Users page in one query
  - `ProjectStatistics(int DocumentCount, int DraftCount, int FailedSyncCount)`
  - `IProjectStatisticsService.GetAsync(IReadOnlyCollection<int> projectIds, CancellationToken ct = default) : Task<IReadOnlyDictionary<int, ProjectStatistics>>` — every requested id present, zeros when empty.

- [ ] **Step 1: Write the failing tests**

Create `tests/DocPro.Data.IntegrationTests/ProjectAdministrationServiceTests.cs`:

```csharp
using DocPro.Data.Cataloguing;
using DocPro.Data.Identity;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §6.1/§6.2: creating and managing projects, and the counts the picker and the projects page show.</summary>
public sealed class ProjectAdministrationServiceTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private ProjectAdministrationService _service = null!;
    private ProjectStatisticsService _statistics = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ProjectAdministrationServiceTests));
        _service = new ProjectAdministrationService(_database);
        _statistics = new ProjectStatisticsService(_database);

        await using var db = _database.CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "u1", UserName = "u1@example.org" },
            new ApplicationUser { Id = "u2", UserName = "u2@example.org" });
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Creating_a_project_trims_the_name_and_records_who_created_it()
    {
        var result = await _service.CreateAsync("  Αρχείο Τύπου  ", "archeio-typou", "admin@example.org", Ct);

        Assert.True(result.Succeeded);
        await using var db = _database.CreateDbContext();
        var project = await db.Projects.SingleAsync(p => p.Id == result.ProjectId, Ct);
        Assert.Equal(("Αρχείο Τύπου", "archeio-typou", true, "admin@example.org"), (project.Name, project.Slug, project.IsActive, project.CreatedBy));
    }

    [Theory]
    [InlineData("", "valid-slug", ProjectAdministrationError.NameRequired)]
    [InlineData("Όνομα", "Not Valid", ProjectAdministrationError.SlugInvalid)]
    [InlineData("Όνομα", "default", ProjectAdministrationError.SlugTaken)]
    public async Task Creating_a_project_refuses_bad_input(string name, string slug, ProjectAdministrationError expected)
    {
        var result = await _service.CreateAsync(name, slug, null, Ct);

        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public async Task Renaming_keeps_the_slug()
    {
        var result = await _service.RenameAsync(_database.ProjectId, "Νέο όνομα", Ct);

        Assert.True(result.Succeeded);
        var overview = (await _service.ListAsync(Ct)).Single();
        Assert.Equal(("Νέο όνομα", "default"), (overview.Name, overview.Slug));
    }

    [Fact]
    public async Task Renaming_or_deactivating_a_missing_project_reports_not_found()
    {
        Assert.Equal(ProjectAdministrationError.NotFound, (await _service.RenameAsync(9999, "x", Ct)).Error);
        Assert.Equal(ProjectAdministrationError.NotFound, (await _service.SetActiveAsync(9999, false, Ct)).Error);
    }

    [Fact]
    public async Task A_project_can_be_deactivated_and_reactivated()
    {
        await _service.SetActiveAsync(_database.ProjectId, false, Ct);
        Assert.False((await _service.ListAsync(Ct)).Single().IsActive);

        await _service.SetActiveAsync(_database.ProjectId, true, Ct);
        Assert.True((await _service.ListAsync(Ct)).Single().IsActive);
    }

    [Fact]
    public async Task Members_are_replaced_from_the_project_side()
    {
        await _service.SetMembersAsync(_database.ProjectId, ["u1", "u2"], Ct);
        await _service.SetMembersAsync(_database.ProjectId, ["u2"], Ct);

        Assert.Equal(["u2"], await _service.GetMemberIdsAsync(_database.ProjectId, Ct));
    }

    [Fact]
    public async Task Projects_are_replaced_from_the_user_side()
    {
        var other = await _database.AddProjectAsync("other");

        await _service.SetProjectsOfUserAsync("u1", [_database.ProjectId, other], Ct);
        await _service.SetProjectsOfUserAsync("u1", [other], Ct);

        Assert.Equal([other], await _service.GetProjectIdsOfUserAsync("u1", Ct));
        Assert.Equal(["u1"], await _service.GetMemberIdsAsync(other, Ct));
        Assert.Equal([other], (await _service.GetMembershipsByUserAsync(Ct))["u1"]);
    }

    [Fact]
    public async Task The_overview_counts_each_projects_own_documents_members_and_settings()
    {
        var other = await _database.AddProjectAsync("other");
        var catalogue = await Catalogue.SeedAsync(_database);
        await AddDocumentAsync(_database.ProjectId, catalogue);
        await using (var db = _database.CreateDbContext())
        {
            db.ProjectSettings.AddRange(
                new ProjectSetting { Section = "Storage", Key = "Provider", Value = "LocalDisk" },
                new ProjectSetting { Section = "Omeka", Key = "Enabled", Value = "true" },
                new ProjectSetting { Section = "Omeka", Key = "SchemaImportedAt", Value = "2026-10-01T00:00:00Z" });
            db.ProjectMembers.Add(new ProjectMember { ProjectId = _database.ProjectId, UserId = "u1" });
            await db.SaveChangesAsync(Ct);
        }

        var overview = (await _service.ListAsync(Ct)).ToDictionary(o => o.Id);

        Assert.Equal((1, 1, true, true, true), (overview[_database.ProjectId].DocumentCount, overview[_database.ProjectId].MemberCount,
            overview[_database.ProjectId].StorageConfigured, overview[_database.ProjectId].PublishingEnabled, overview[_database.ProjectId].SchemaImported));
        Assert.Equal((0, 0, false, false, false), (overview[other].DocumentCount, overview[other].MemberCount,
            overview[other].StorageConfigured, overview[other].PublishingEnabled, overview[other].SchemaImported));
    }

    [Fact]
    public async Task Statistics_cover_every_requested_project_with_zeros_when_empty()
    {
        var other = await _database.AddProjectAsync("other");
        var catalogue = await Catalogue.SeedAsync(_database);
        var documentId = await AddDocumentAsync(_database.ProjectId, catalogue);
        await using (var db = _database.CreateDbContext())
        {
            db.SyncOutboxes.Add(new SyncOutbox
            {
                DocumentId = documentId,
                Operation = SyncOperation.Publish,
                State = SyncOutboxState.Failed,
                NextAttemptAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        var statistics = await _statistics.GetAsync([_database.ProjectId, other], Ct);

        Assert.Equal(new ProjectStatistics(1, 1, 1), statistics[_database.ProjectId]);
        Assert.Equal(new ProjectStatistics(0, 0, 0), statistics[other]);
    }

    private async Task<int> AddDocumentAsync(int projectId, Catalogue catalogue)
    {
        var document = Document.CreateDraft("Πρακτικό", catalogue.Classification, catalogue.ImportedTemplateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        await using var db = _database.CreateDbContext(projectId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Id;
    }
}
```

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectAdministrationServiceTests"`
Expected: build FAILS — the types do not exist.

- [ ] **Step 2: Implement the result and overview types**

Create `src/DocPro.Data/Projects/ProjectAdministrationError.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>Codes rather than messages: the Projects page turns each into localised text.</summary>
public enum ProjectAdministrationError
{
    None,
    NameRequired,
    SlugInvalid,
    SlugTaken,
    NotFound,
}
```

Create `src/DocPro.Data/Projects/ProjectAdministrationResult.cs`:

```csharp
namespace DocPro.Data.Projects;

public sealed record ProjectAdministrationResult(ProjectAdministrationError Error, int? ProjectId = null)
{
    public bool Succeeded => Error == ProjectAdministrationError.None;

    public static ProjectAdministrationResult Success(int? projectId = null) => new(ProjectAdministrationError.None, projectId);

    public static ProjectAdministrationResult Failure(ProjectAdministrationError error) => new(error);
}
```

Create `src/DocPro.Data/Projects/ProjectOverview.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>One row of the Projects page: identity, status and the setup checklist (spec §6.1).</summary>
public sealed record ProjectOverview(
    int Id,
    string Name,
    string Slug,
    bool IsActive,
    int MemberCount,
    int DocumentCount,
    bool StorageConfigured,
    bool PublishingEnabled,
    bool SchemaImported);
```

Create `src/DocPro.Data/Projects/ProjectStatistics.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>The numbers on a project's picker card (spec §5.6).</summary>
public sealed record ProjectStatistics(int DocumentCount, int DraftCount, int FailedSyncCount);
```

- [ ] **Step 3: Implement the services**

Create `src/DocPro.Data/Projects/IProjectAdministrationService.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>The Administrator's project management (spec §6.1/§6.2). Membership is one table, editable from either side.</summary>
public interface IProjectAdministrationService
{
    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<ProjectOverview>> ListAsync(CancellationToken cancellationToken = default);

    Task<ProjectAdministrationResult> CreateAsync(string name, string slug, string? createdBy, CancellationToken cancellationToken = default);

    /// <summary>The name only — slugs never change (spec §6.1).</summary>
    Task<ProjectAdministrationResult> RenameAsync(int projectId, string name, CancellationToken cancellationToken = default);

    Task<ProjectAdministrationResult> SetActiveAsync(int projectId, bool isActive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetMemberIdsAsync(int projectId, CancellationToken cancellationToken = default);

    Task SetMembersAsync(int projectId, IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<int>> GetProjectIdsOfUserAsync(string userId, CancellationToken cancellationToken = default);

    Task SetProjectsOfUserAsync(string userId, IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default);

    /// <summary>Project ids per user id, for the Users page — one query instead of one per row.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<int>>> GetMembershipsByUserAsync(CancellationToken cancellationToken = default);
}
```

Create `src/DocPro.Data/Projects/ProjectAdministrationService.cs`:

```csharp
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectAdministrationService(IDbContextFactory<DocProDbContext> dbFactory) : IProjectAdministrationService
{
    public async Task<IReadOnlyList<ProjectOverview>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);

        var members = await db.ProjectMembers
            .GroupBy(m => m.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Count, cancellationToken);

        // Cross-project on purpose (spec §4.2 allowed call sites): this page is the one place that
        // looks at every project at once. The soft-delete filter still applies.
        var documents = await db.Documents
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .GroupBy(d => EF.Property<int>(d, ProjectScoping.PropertyName))
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Count, cancellationToken);

        // Only non-secret keys are read, so nothing here needs unprotecting.
        var settings = await db.ProjectSettings
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(s => (s.Section == "Storage" && s.Key == "Provider")
                || (s.Section == "Omeka" && (s.Key == "Enabled" || s.Key == "SchemaImportedAt")))
            .Select(s => new { ProjectId = EF.Property<int>(s, ProjectScoping.PropertyName), s.Section, s.Key, s.Value })
            .ToListAsync(cancellationToken);

        bool Has(int projectId, string section, string key, Func<string, bool> test) =>
            settings.Any(s => s.ProjectId == projectId && s.Section == section && s.Key == key && test(s.Value));

        return
        [
            .. projects.Select(p => new ProjectOverview(
                p.Id,
                p.Name,
                p.Slug,
                p.IsActive,
                members.GetValueOrDefault(p.Id),
                documents.GetValueOrDefault(p.Id),
                StorageConfigured: Has(p.Id, "Storage", "Provider", v => !string.IsNullOrWhiteSpace(v)),
                PublishingEnabled: Has(p.Id, "Omeka", "Enabled", v => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)),
                SchemaImported: Has(p.Id, "Omeka", "SchemaImportedAt", v => !string.IsNullOrWhiteSpace(v)))),
        ];
    }

    public async Task<ProjectAdministrationResult> CreateAsync(string name, string slug, string? createdBy, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.NameRequired);
        }

        if (!ProjectSlug.IsValid(slug))
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.SlugInvalid);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Projects.AnyAsync(p => p.Slug == slug, cancellationToken))
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.SlugTaken);
        }

        var project = new Project
        {
            Name = name.Trim(),
            Slug = slug,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = createdBy,
        };
        db.Projects.Add(project);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (await SlugTakenAsync(slug, cancellationToken))
        {
            // Two administrators picked the same slug at the same moment; the unique index decided.
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.SlugTaken);
        }

        return ProjectAdministrationResult.Success(project.Id);
    }

    public async Task<ProjectAdministrationResult> RenameAsync(int projectId, string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.NameRequired);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var updated = await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, name.Trim()), cancellationToken);

        return updated == 0 ? ProjectAdministrationResult.Failure(ProjectAdministrationError.NotFound) : ProjectAdministrationResult.Success(projectId);
    }

    public async Task<ProjectAdministrationResult> SetActiveAsync(int projectId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var updated = await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, isActive), cancellationToken);

        return updated == 0 ? ProjectAdministrationResult.Failure(ProjectAdministrationError.NotFound) : ProjectAdministrationResult.Success(projectId);
    }

    public async Task<IReadOnlyList<string>> GetMemberIdsAsync(int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ProjectMembers.Where(m => m.ProjectId == projectId).Select(m => m.UserId).OrderBy(id => id).ToListAsync(cancellationToken);
    }

    public async Task SetMembersAsync(int projectId, IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var wanted = userIds.ToHashSet(StringComparer.Ordinal);
        var current = await db.ProjectMembers.Where(m => m.ProjectId == projectId).ToListAsync(cancellationToken);

        db.ProjectMembers.RemoveRange(current.Where(m => !wanted.Contains(m.UserId)));
        db.ProjectMembers.AddRange(wanted
            .Where(id => current.All(m => !string.Equals(m.UserId, id, StringComparison.Ordinal)))
            .Select(id => new ProjectMember { ProjectId = projectId, UserId = id }));

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<int>> GetProjectIdsOfUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ProjectMembers.Where(m => m.UserId == userId).Select(m => m.ProjectId).OrderBy(id => id).ToListAsync(cancellationToken);
    }

    public async Task SetProjectsOfUserAsync(string userId, IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var wanted = projectIds.ToHashSet();
        var current = await db.ProjectMembers.Where(m => m.UserId == userId).ToListAsync(cancellationToken);

        db.ProjectMembers.RemoveRange(current.Where(m => !wanted.Contains(m.ProjectId)));
        db.ProjectMembers.AddRange(wanted
            .Where(id => current.All(m => m.ProjectId != id))
            .Select(id => new ProjectMember { ProjectId = id, UserId = userId }));

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<int>>> GetMembershipsByUserAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.ProjectMembers.AsNoTracking().ToListAsync(cancellationToken);

        return rows
            .GroupBy(m => m.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<int>)[.. g.Select(m => m.ProjectId).Order()], StringComparer.Ordinal);
    }

    private async Task<bool> SlugTakenAsync(string slug, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Projects.AnyAsync(p => p.Slug == slug, cancellationToken);
    }
}
```

Create `src/DocPro.Data/Projects/IProjectStatisticsService.cs`:

```csharp
namespace DocPro.Data.Projects;

public interface IProjectStatisticsService
{
    /// <summary>Counts for each of <paramref name="projectIds"/>; every id is present, with zeros when it has nothing.</summary>
    Task<IReadOnlyDictionary<int, ProjectStatistics>> GetAsync(IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default);
}
```

Create `src/DocPro.Data/Projects/ProjectStatisticsService.cs`:

```csharp
using DocPro.Data.Cataloguing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

/// <summary>
/// The picker's per-project counts (spec §5.6). Cross-project by design — one of the allowed call
/// sites in spec §4.2 — and limited to the ids the caller passes, which the picker takes from
/// <see cref="IProjectAccess.ListAccessibleAsync"/>.
/// </summary>
public sealed class ProjectStatisticsService(IDbContextFactory<DocProDbContext> dbFactory) : IProjectStatisticsService
{
    public async Task<IReadOnlyDictionary<int, ProjectStatistics>> GetAsync(IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var documents = await db.Documents
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(d => projectIds.Contains(EF.Property<int>(d, ProjectScoping.PropertyName)))
            .GroupBy(d => EF.Property<int>(d, ProjectScoping.PropertyName))
            .Select(g => new { ProjectId = g.Key, Total = g.Count(), Drafts = g.Count(d => d.Status == DocumentStatus.Draft) })
            .ToDictionaryAsync(x => x.ProjectId, cancellationToken);

        var failed = await db.SyncOutboxes
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(o => o.State == SyncOutboxState.Failed && projectIds.Contains(EF.Property<int>(o, ProjectScoping.PropertyName)))
            .GroupBy(o => EF.Property<int>(o, ProjectScoping.PropertyName))
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Count, cancellationToken);

        return projectIds.Distinct().ToDictionary(
            id => id,
            id => new ProjectStatistics(
                documents.TryGetValue(id, out var d) ? d.Total : 0,
                documents.TryGetValue(id, out var drafts) ? drafts.Drafts : 0,
                failed.GetValueOrDefault(id)));
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectAdministrationServiceTests"`
Expected: PASS (11 test cases).

- [ ] **Step 5: Register**

In `src/DocPro.Web/Program.cs` after `IProjectAccess`:

```csharp
builder.Services.AddScoped<IProjectAdministrationService, ProjectAdministrationService>();
builder.Services.AddScoped<IProjectStatisticsService, ProjectStatisticsService>();
```

- [ ] **Step 6: Commit**

```bash
git add src/DocPro.Data/Projects src/DocPro.Web/Program.cs tests/DocPro.Data.IntegrationTests/ProjectAdministrationServiceTests.cs
git commit -m "Add project administration and picker statistics services

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 8: `/files/{id}` checks the file's project

**Files:**
- Create: `src/DocPro.Data/Cataloguing/ProjectFile.cs`, `src/DocPro.Web/ProjectFileAccess.cs`
- Modify: `src/DocPro.Data/Cataloguing/IDocumentService.cs:16`, `src/DocPro.Data/Cataloguing/DocumentService.cs:22-26`, `src/DocPro.Web/FileEndpoints.cs`
- Modify: `tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj` (add NSubstitute)
- Test: `tests/DocPro.Web.Tests/FileAccessTests.cs`, `tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs` (two tests added)

**Interfaces:**
- Consumes: `IProjectAccess.CanAccessAsync` (Task 6), `IProjectContext` (Task 3).
- Produces:
  - `ProjectFile(DocumentFile File, int ProjectId)` record.
  - `IDocumentService.FindFileAcrossProjectsAsync(int fileId, CancellationToken ct = default) : Task<ProjectFile?>` — replaces `GetFileAsync` (which is removed; `FileEndpoints` was its only caller).
  - `ProjectFileAccess.FindServableAsync(int fileId, ClaimsPrincipal user, IDocumentService documents, IProjectAccess access, IProjectContext projectContext, CancellationToken ct) : Task<DocumentFile?>` (internal static).

- [ ] **Step 1: Write the failing data tests**

Append to `tests/DocPro.Data.IntegrationTests/DocumentServiceTests.cs` (inside the class; add `using DocPro.Data.Projects;`):

```csharp
    [Fact]
    public async Task A_file_is_found_from_any_project_together_with_its_project()
    {
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", _catalogue.Classification, _catalogue.ImportedTemplateId);
        await _service.AddAsync(document, "cataloguer", Ct);
        var fileId = await AddFileAsync(document.Id);
        var other = await _database.AddProjectAsync("other");
        var serviceInOtherProject = new DocumentService(_database.ForProject(other), _resolver, _clock);

        var found = await serviceInOtherProject.FindFileAcrossProjectsAsync(fileId, Ct);

        Assert.Equal((fileId, _database.ProjectId), (found?.File.Id, found?.ProjectId));
    }

    [Fact]
    public async Task A_file_of_a_deleted_record_is_not_servable()
    {
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", _catalogue.Classification, _catalogue.ImportedTemplateId);
        await _service.AddAsync(document, "cataloguer", Ct);
        var fileId = await AddFileAsync(document.Id);
        await using (var db = _database.CreateDbContext())
        {
            var stored = await db.Documents.SingleAsync(d => d.Id == document.Id, Ct);
            stored.SoftDelete(Start);
            await db.SaveChangesAsync(Ct);
        }

        Assert.Null(await _service.FindFileAcrossProjectsAsync(fileId, Ct));
    }

    private async Task<int> AddFileAsync(int documentId)
    {
        await using var db = _database.CreateDbContext();
        var file = new DocumentFile
        {
            DocumentId = documentId,
            SortOrder = 1,
            StorageProvider = "LocalDisk",
            RelativePath = "2026/1.jpg",
            FileName = "1.jpg",
            MimeType = "image/jpeg",
        };
        db.DocumentFiles.Add(file);
        await db.SaveChangesAsync(Ct);
        return file.Id;
    }
```

(`Start` is the existing `DateTimeOffset` constant of `DocumentServiceTests`; if that class names it differently, use its clock: `_clock.GetUtcNow()`.)

- [ ] **Step 2: Write the failing web tests**

Add NSubstitute to `tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj` in the `PackageReference` item group:

```xml
    <PackageReference Include="NSubstitute" />
```

Create `tests/DocPro.Web.Tests/FileAccessTests.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using NSubstitute;

namespace DocPro.Web.Tests;

/// <summary>
/// Spec §5.3: <c>/files/{id}</c> has no project in its URL, so the file decides — and the user must
/// be allowed into that project before a byte is read, or the answer is the same 404 as a missing file.
/// </summary>
public sealed class FileAccessTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "cat")], "test"));

    private readonly IDocumentService _documents = Substitute.For<IDocumentService>();
    private readonly IProjectAccess _access = Substitute.For<IProjectAccess>();
    private readonly IProjectContext _projectContext = Substitute.For<IProjectContext>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DocumentFile File(int id) => new()
    {
        Id = id,
        DocumentId = 1,
        StorageProvider = "LocalDisk",
        RelativePath = "2026/1.jpg",
        FileName = "1.jpg",
        MimeType = "image/jpeg",
    };

    [Fact]
    public async Task A_file_in_a_project_the_user_cannot_open_is_not_found()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns(new ProjectFile(File(5), 9));
        _access.CanAccessAsync(User, 9, Arg.Any<CancellationToken>()).Returns(false);

        var file = await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct);

        Assert.Null(file);
        _projectContext.DidNotReceive().Set(Arg.Any<int>());
    }

    [Fact]
    public async Task A_file_in_an_accessible_project_switches_the_request_to_that_project()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns(new ProjectFile(File(5), 9));
        _access.CanAccessAsync(User, 9, Arg.Any<CancellationToken>()).Returns(true);

        var file = await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct);

        Assert.Equal(5, file?.Id);
        _projectContext.Received(1).Set(9);
    }

    [Fact]
    public async Task A_missing_file_is_not_found_without_asking_about_access()
    {
        _documents.FindFileAcrossProjectsAsync(5, Arg.Any<CancellationToken>()).Returns((ProjectFile?)null);

        Assert.Null(await ProjectFileAccess.FindServableAsync(5, User, _documents, _access, _projectContext, Ct));
        await _access.DidNotReceive().CanAccessAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
```

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj --filter-class "*FileAccessTests"`
Expected: build FAILS — `ProjectFile`, `FindFileAcrossProjectsAsync`, `ProjectFileAccess` do not exist.

- [ ] **Step 3: Implement the data side**

Create `src/DocPro.Data/Cataloguing/ProjectFile.cs`:

```csharp
namespace DocPro.Data.Cataloguing;

/// <summary>A scan together with the project it belongs to — what <c>/files/{id}</c> needs to decide access.</summary>
public sealed record ProjectFile(DocumentFile File, int ProjectId);
```

In `src/DocPro.Data/Cataloguing/IDocumentService.cs` replace

```csharp
    Task<DocumentFile?> GetFileAsync(int fileId, CancellationToken cancellationToken = default);
```

with

```csharp
    /// <summary>
    /// The one lookup by bare id that crosses projects (spec §5.3): the caller must check access to
    /// <see cref="ProjectFile.ProjectId"/> before serving anything. Null for a missing file or one
    /// whose record is soft-deleted.
    /// </summary>
    Task<ProjectFile?> FindFileAcrossProjectsAsync(int fileId, CancellationToken cancellationToken = default);
```

In `src/DocPro.Data/Cataloguing/DocumentService.cs` replace the `GetFileAsync` method with:

```csharp
    public async Task<ProjectFile?> FindFileAcrossProjectsAsync(int fileId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        return await db.DocumentFiles
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(f => f.Id == fileId
                // Keeps the soft-delete filter: a deleted record's scans stop being servable.
                && db.Documents.IgnoreQueryFilters([ProjectScoping.FilterName]).Any(d => d.Id == f.DocumentId))
            .Select(f => new ProjectFile(f, EF.Property<int>(f, ProjectScoping.PropertyName)))
            .SingleOrDefaultAsync(cancellationToken);
    }
```

Add `using DocPro.Data.Projects;` to `DocumentService.cs`.

- [ ] **Step 4: Implement the web side**

Create `src/DocPro.Web/ProjectFileAccess.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;

namespace DocPro.Web;

/// <summary>
/// The decision behind <c>/files/{id}</c>, apart from the endpoint so it can be tested without a
/// host. Named so it does not shadow <see cref="System.IO.FileAccess"/> inside this namespace.
/// </summary>
internal static class ProjectFileAccess
{
    /// <summary>
    /// The file, if the user may open its project — and the request switched to that project, so
    /// the content reader resolves that project's storage. Null for both "missing" and "not yours":
    /// the caller answers 404 either way, which reveals nothing about other projects.
    /// </summary>
    public static async Task<DocumentFile?> FindServableAsync(
        int fileId,
        ClaimsPrincipal user,
        IDocumentService documents,
        IProjectAccess access,
        IProjectContext projectContext,
        CancellationToken cancellationToken)
    {
        var found = await documents.FindFileAcrossProjectsAsync(fileId, cancellationToken);
        if (found is null || !await access.CanAccessAsync(user, found.ProjectId, cancellationToken))
        {
            return null;
        }

        projectContext.Set(found.ProjectId);
        return found.File;
    }
}
```

In `src/DocPro.Web/FileEndpoints.cs` replace the `MapGet` handler with:

```csharp
        endpoints.MapGet("/files/{fileId:int}", async (
            int fileId,
            HttpContext context,
            IDocumentService documentService,
            IProjectAccess projectAccess,
            IProjectContext projectContext,
            IDocumentFileContentReader contentReader,
            CancellationToken cancellationToken) =>
        {
            var file = await ProjectFileAccess.FindServableAsync(fileId, context.User, documentService, projectAccess, projectContext, cancellationToken);
            if (file is null)
            {
                return Results.NotFound();
            }

            var content = await contentReader.OpenAsync(file, cancellationToken);
            return content is null ? Results.NotFound() : await ServeAsync(context.Response, content, file.FileName, cancellationToken);
        }).RequireAuthorization().RequireRateLimiting(RateLimiting.FilesPolicy);
```

Add `using DocPro.Data.Projects;`.

- [ ] **Step 5: Run the tests**

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj` then `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*DocumentServiceTests"`
Expected: both PASS.

- [ ] **Step 6: Commit**

```bash
git add src tests
git commit -m "Serve /files only to users who may open the file's project

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 9: `ProjectPageBase` and the document pages under `/p/{slug}`

**Files:**
- Create: `src/DocPro.Web/Components/Projects/ProjectPageGate.cs`, `src/DocPro.Web/Components/Projects/ProjectPageBase.cs`
- Modify: `src/DocPro.Web/Components/_Imports.razor`, `src/DocPro.Web/Program.cs`, `src/DocPro.Web/Services/DocumentClipboard.cs`
- Modify: `src/DocPro.Web/Components/Pages/Documents/DocumentList.razor`, `DocumentEntry.razor`, `StorageFilePicker.razor`
- Modify: `src/DocPro.Web/Resources/Components/Pages/Documents/StorageFilePicker.resx`, `StorageFilePicker.en.resx`
- Test: `tests/DocPro.Web.Tests/ProjectPageGateTests.cs`, `tests/DocPro.Web.Tests/DocumentClipboardTests.cs`

**Interfaces:**
- Consumes: `IProjectAccess` (Task 6), `IProjectContext` (Task 3), `StorageNotConfiguredException` (Task 4).
- Produces:
  - `ProjectPageGate.EnterAsync(ClaimsPrincipal user, string slug, int? previousProjectId, CancellationToken ct = default) : Task<ProjectSummary?>` (scoped service, `internal sealed`).
  - `abstract class ProjectPageBase : ComponentBase` with `[Parameter] string Slug`, `protected ProjectSummary Project`, `protected string ProjectBase` (= `"/p/{slug}"`).
  - `DocumentClipboard.Set(string userName, int projectId, DocumentClipboardEntry entry)`, `DocumentClipboard.Get(string? userName, int projectId)`.
  - `StorageFilePicker` parameter `[Parameter] public string ProjectSlug { get; set; }`.
  - Routes: `/p/{Slug}/documents`, `/p/{Slug}/documents/new`, `/p/{Slug}/documents/{Id:int}`.

Why a gate plus a base class: pages are per-page interactive, so `Routes.razor`/`MainLayout` run in the HTTP request's scope while the page runs in the circuit's — the project must be set by the page itself, before its own `OnInitialized{Async}`/`OnParametersSet{Async}` (spec §5.2). `NavigationManager.NotFound()` is a no-op once a per-page interactive component is interactive, so denial navigates to `/not-found`. The decision lives in `ProjectPageGate` so it is unit-testable without bUnit.

- [ ] **Step 1: Write the failing gate and clipboard tests**

Create `tests/DocPro.Web.Tests/ProjectPageGateTests.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Projects;
using DocPro.Web.Components.Projects;
using NSubstitute;

namespace DocPro.Web.Tests;

/// <summary>Spec §5.2: what happens when a project page is entered — before the page loads anything.</summary>
public sealed class ProjectPageGateTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "cat")], "test"));
    private static readonly ProjectSummary Archive = new(4, "Αρχείο", "archive", true);

    private readonly IProjectAccess _access = Substitute.For<IProjectAccess>();
    private readonly IProjectContext _context = Substitute.For<IProjectContext>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_project_the_user_cannot_open_is_refused_before_anything_is_set()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns((ProjectSummary?)null);

        var project = await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", null, Ct);

        Assert.Null(project);
        _context.DidNotReceive().Set(Arg.Any<int>());
        await _access.DidNotReceive().RememberAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Entering_a_project_sets_it_and_remembers_it()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns(Archive);

        var project = await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", null, Ct);

        Assert.Equal(Archive, project);
        _context.Received(1).Set(4);
        await _access.Received(1).RememberAsync(User, 4, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Staying_in_the_same_project_does_not_write_the_last_project_again()
    {
        _access.FindAccessibleAsync(User, "archive", Arg.Any<CancellationToken>()).Returns(Archive);

        await new ProjectPageGate(_access, _context).EnterAsync(User, "archive", previousProjectId: 4, Ct);

        _context.Received(1).Set(4);
        await _access.DidNotReceive().RememberAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
```

Create `tests/DocPro.Web.Tests/DocumentClipboardTests.cs`:

```csharp
using DocPro.Data.Cataloguing;
using DocPro.Web.Services;

namespace DocPro.Web.Tests;

/// <summary>Spec §5.6: a copied record carries one project's categories and fields, so it only pastes inside that project.</summary>
public sealed class DocumentClipboardTests
{
    private static readonly DocumentClipboardEntry Entry =
        new("Πρακτικό", new DocumentClassification(1, null, 1), null, null, null, new CustomFieldValues());

    [Fact]
    public void A_copy_made_in_one_project_is_not_offered_in_another()
    {
        var clipboard = new DocumentClipboard();

        clipboard.Set("cat", projectId: 1, Entry);

        Assert.Same(Entry, clipboard.Get("cat", projectId: 1));
        Assert.Null(clipboard.Get("cat", projectId: 2));
    }

    [Fact]
    public void Each_user_has_their_own_clipboard()
    {
        var clipboard = new DocumentClipboard();

        clipboard.Set("cat", projectId: 1, Entry);

        Assert.Null(clipboard.Get("other", projectId: 1));
        Assert.Null(clipboard.Get(null, projectId: 1));
    }
}
```

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj --filter-class "*ProjectPageGateTests" --filter-class "*DocumentClipboardTests"`
Expected: build FAILS — `ProjectPageGate` does not exist and `DocumentClipboard.Set` has no `projectId` overload.

- [ ] **Step 2: Implement the gate and the base class**

Create `src/DocPro.Web/Components/Projects/ProjectPageGate.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Projects;

namespace DocPro.Web.Components.Projects;

/// <summary>
/// Entering a project page (spec §5.2): checked on every navigation, never cached, so a removed
/// member is refused at their next click. Scoped — in a circuit, the IProjectContext it sets is the
/// one every service on that page reads.
/// </summary>
internal sealed class ProjectPageGate(IProjectAccess access, IProjectContext projectContext)
{
    /// <returns>The project, or null when the user may not open it (or it does not exist — the same answer on purpose).</returns>
    public async Task<ProjectSummary?> EnterAsync(ClaimsPrincipal user, string slug, int? previousProjectId, CancellationToken cancellationToken = default)
    {
        var project = await access.FindAccessibleAsync(user, slug, cancellationToken);
        if (project is null)
        {
            return null;
        }

        projectContext.Set(project.Id);
        if (previousProjectId != project.Id)
        {
            await access.RememberAsync(user, project.Id, cancellationToken);
        }

        return project;
    }
}
```

Create `src/DocPro.Web/Components/Projects/ProjectPageBase.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace DocPro.Web.Components.Projects;

/// <summary>
/// Base of every page under <c>/p/{slug}/…</c>. Sets the circuit's current project in
/// <see cref="SetParametersAsync"/> — before the page's own OnInitialized/OnParametersSet run — or
/// sends the user to the not-found page without running the page at all.
/// </summary>
public abstract class ProjectPageBase : ComponentBase
{
    [Parameter]
    public string Slug { get; set; } = string.Empty;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private ProjectPageGate Gate { get; set; } = null!;

    [Inject]
    private NavigationManager ProjectNavigation { get; set; } = null!;

    private int? _enteredProjectId;

    /// <summary>The project this page belongs to. Set before any of the page's lifecycle methods run.</summary>
    protected ProjectSummary Project { get; private set; } = null!;

    /// <summary>"/p/{slug}" — prefix every link that stays inside the project with it.</summary>
    protected string ProjectBase => $"/p/{Project.Slug}";

    public override async Task SetParametersAsync(ParameterView parameters)
    {
        parameters.SetParameterProperties(this);

        var user = AuthenticationStateTask is null ? new ClaimsPrincipal() : (await AuthenticationStateTask).User;
        var project = await Gate.EnterAsync(user, Slug, _enteredProjectId);
        if (project is null)
        {
            // NavigationManager.NotFound() does nothing on an interactive per-page component.
            ProjectNavigation.NavigateTo("/not-found", replace: true);
            return;
        }

        _enteredProjectId = project.Id;
        Project = project;
        await base.SetParametersAsync(ParameterView.Empty);
    }
}
```

In `src/DocPro.Web/Components/_Imports.razor` add:

```razor
@using DocPro.Web.Components.Projects
```

In `src/DocPro.Web/Program.cs` after the `IProjectStatisticsService` registration add:

```csharp
builder.Services.AddScoped<DocPro.Web.Components.Projects.ProjectPageGate>();
```

- [ ] **Step 3: Key the clipboard by project**

Replace the body of `src/DocPro.Web/Services/DocumentClipboard.cs` with:

```csharp
using System.Collections.Concurrent;

namespace DocPro.Web.Services;

/// <summary>
/// Holds the most recently copied record per user and project, so Copy on one record and Paste on
/// another survive the page reload that the entry screen does between records (Save &amp; New
/// navigates). Per project because a record's classification and fields only exist in its own
/// project (spec §5.6). A singleton and not circuit state for the same reason as before; one entry
/// per user and project, overwritten by the next Copy. Lost on restart, which is what a clipboard
/// should do.
/// </summary>
public sealed class DocumentClipboard
{
    private readonly ConcurrentDictionary<(string UserName, int ProjectId), DocumentClipboardEntry> _entries = new();

    public void Set(string userName, int projectId, DocumentClipboardEntry entry) => _entries[(userName, projectId)] = entry;

    /// <summary>What this user last copied in this project, or <see langword="null"/> — including for an unauthenticated caller.</summary>
    public DocumentClipboardEntry? Get(string? userName, int projectId) =>
        userName is not null && _entries.TryGetValue((userName, projectId), out var entry) ? entry : null;
}
```

- [ ] **Step 4: Move the document pages**

`src/DocPro.Web/Components/Pages/Documents/DocumentList.razor`:
- line 1: `@page "/documents"` → `@page "/p/{Slug}/documents"`
- add `@inherits ProjectPageBase` directly below the `@page` line
- line 50: `Href="@($"/documents/{item.Id}")"` → `Href="@($"{ProjectBase}/documents/{item.Id}")"`
- line 301: `NavigationManager.NavigateTo("/documents/new")` → `NavigationManager.NavigateTo($"{ProjectBase}/documents/new")`

`src/DocPro.Web/Components/Pages/Documents/DocumentEntry.razor`:
- lines 1–2: `@page "/documents/new"` → `@page "/p/{Slug}/documents/new"`; `@page "/documents/{Id:int}"` → `@page "/p/{Slug}/documents/{Id:int}"`
- add `@inherits ProjectPageBase` below them
- line 215: `<a href="/documents/@duplicateOf.Id">` → `<a href="@($"{ProjectBase}/documents/{duplicateOf.Id}")">`
- line 532: `await ReplaceUrlAsync($"/documents/{document.Id}");` → `await ReplaceUrlAsync($"{ProjectBase}/documents/{document.Id}");`
- line 895: `await ReplaceUrlAsync("/documents/new");` → `await ReplaceUrlAsync($"{ProjectBase}/documents/new");`
- line 877 (comment): `NavigateTo("/documents/new")` → `NavigateTo(".../documents/new")`
- line 135: `Clipboard.Get(currentUserName)` → `Clipboard.Get(currentUserName, Project.Id)`
- line 910: `Clipboard.Set(currentUserName, DocumentClipboardEntry.Capture(document));` → `Clipboard.Set(currentUserName, Project.Id, DocumentClipboardEntry.Capture(document));`
- line 918: `Clipboard.Get(currentUserName)` → `Clipboard.Get(currentUserName, Project.Id)`
- line 71: on the `<StorageFilePicker` element add the attribute `ProjectSlug="@Project.Slug"`

(Line numbers are from the pre-change file; search for the quoted text if they have shifted.)

- [ ] **Step 5: Friendly message when the project has no storage**

In `src/DocPro.Web/Components/Pages/Documents/StorageFilePicker.razor`:

(a) Add to the `@code` block, next to the other `[Parameter]`s:

```csharp
    /// <summary>The project's slug, for the administrator's link to its storage settings.</summary>
    [Parameter]
    public string ProjectSlug { get; set; } = string.Empty;

    private bool storageNotConfigured;
```

(b) In `LoadFolderAsync`, set `storageNotConfigured = false;` next to `errorMessage = null;`, and add this catch **before** the existing `catch (Exception ex) when (ex is not OperationCanceledException)`:

```csharp
        catch (StorageNotConfiguredException)
        {
            storageNotConfigured = true;
        }
```

(c) Next to the existing `@if (errorMessage is not null)` alert (line ~21) add:

```razor
            @if (storageNotConfigured)
            {
                <div class="admin-alert admin-alert-error">
                    @L["StorageNotConfigured"]
                    <AuthorizeView Roles="@DocProRoles.Administrator">
                        <a href="@($"/p/{ProjectSlug}/admin/storage")">@L["StorageNotConfiguredLink"]</a>
                    </AuthorizeView>
                </div>
            }
```

(d) Add these entries to `src/DocPro.Web/Resources/Components/Pages/Documents/StorageFilePicker.resx` (Greek):

```xml
  <data name="StorageNotConfigured" xml:space="preserve">
    <value>Δεν έχει ρυθμιστεί ακόμη χώρος αποθήκευσης για αυτό το έργο.</value>
  </data>
  <data name="StorageNotConfiguredLink" xml:space="preserve">
    <value>Ρύθμιση αποθήκευσης</value>
  </data>
```

and to `StorageFilePicker.en.resx`:

```xml
  <data name="StorageNotConfigured" xml:space="preserve">
    <value>No storage has been set up for this project yet.</value>
  </data>
  <data name="StorageNotConfiguredLink" xml:space="preserve">
    <value>Set up storage</value>
  </data>
```

- [ ] **Step 6: Run the tests and build**

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj`
Expected: PASS (including the 5 new tests).

- [ ] **Step 7: Smoke-test in the running app**

Use the repo's `run-docpro-web` skill (`src/DocPro.Web/.claude/skills/run-docpro-web/SKILL.md`) to start the app and drive it. Sign in as the seeded administrator and verify:
1. `/p/default/documents` lists the existing records; "New" opens `/p/default/documents/new`; saving rewrites the address to `/p/default/documents/{id}`.
2. `/p/does-not-exist/documents` lands on the not-found page.
3. Opening a scan in the viewer still loads through `/files/{id}`.

Expected: all three behave as described. Record anything else odd in the commit message body rather than fixing it here.

- [ ] **Step 8: Commit**

```bash
git add src/DocPro.Web tests/DocPro.Web.Tests
git commit -m "Move document pages under /p/{slug} behind ProjectPageBase

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 10: Per-project admin pages under `/p/{slug}/admin`

**Files:**
- Modify: `src/DocPro.Web/Components/Pages/Admin/{AppSettings,PublishingSettings,SchemaImport,Categories,DocumentTypes,FieldDefinitions,Vocabularies,SyncAdministration}.razor`

**Interfaces:**
- Consumes: `ProjectPageBase` (Task 9).
- Produces routes: `/p/{Slug}/admin/storage`, `/p/{Slug}/admin/publishing`, `/p/{Slug}/admin/publishing/schema`, `/p/{Slug}/admin/categories`, `/p/{Slug}/admin/document-types`, `/p/{Slug}/admin/fields`, `/p/{Slug}/admin/vocabularies`, `/p/{Slug}/admin/sync`. `/admin/users` and `/admin/shortcuts` stay global and unchanged.

`SubCategoriesDetail.razor` and `VocabularyTermsDetail.razor` are child components rendered inside `Categories`/`Vocabularies`; they share the page's circuit scope and need no change.

- [ ] **Step 1: Change the routes and base class**

For each page, replace the `@page` line and add `@inherits ProjectPageBase` directly below it. Keep `@attribute [Authorize(Roles = DocProRoles.Administrator)]` and `@rendermode …` as they are.

| File | Old `@page` | New `@page` |
|---|---|---|
| `AppSettings.razor` | `/admin/settings` | `/p/{Slug}/admin/storage` |
| `PublishingSettings.razor` | `/admin/publishing` | `/p/{Slug}/admin/publishing` |
| `SchemaImport.razor` | `/admin/publishing/schema` | `/p/{Slug}/admin/publishing/schema` |
| `Categories.razor` | `/admin/categories` | `/p/{Slug}/admin/categories` |
| `DocumentTypes.razor` | `/admin/document-types` | `/p/{Slug}/admin/document-types` |
| `FieldDefinitions.razor` | `/admin/fields` | `/p/{Slug}/admin/fields` |
| `Vocabularies.razor` | `/admin/vocabularies` | `/p/{Slug}/admin/vocabularies` |
| `SyncAdministration.razor` | `/admin/sync` | `/p/{Slug}/admin/sync` |

- [ ] **Step 2: Fix the two in-project links**

- `PublishingSettings.razor:82`: `Navigation.NavigateTo("admin/publishing/schema")` → `Navigation.NavigateTo($"{ProjectBase}/admin/publishing/schema")`
- `SchemaImport.razor:9`: `<a href="admin/publishing">` → `<a href="@($"{ProjectBase}/admin/publishing")">`

Then search the eight files for any remaining `"admin/` or `"/admin/` literal and prefix it with `{ProjectBase}` the same way (none other is expected).

- [ ] **Step 3: Build and run all tests**

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj` then `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj`
Expected: Build succeeded; tests PASS.

- [ ] **Step 4: Smoke-test**

With the `run-docpro-web` skill, as administrator: open each of the eight new URLs under `/p/default/admin/…`; each must load with the Default project's existing data (fields, categories, storage settings, Omeka settings). Confirm the old address `/admin/fields` now shows the not-found page. (A second project to switch between arrives with the Projects page in Task 12.)

- [ ] **Step 5: Commit**

```bash
git add src/DocPro.Web/Components/Pages/Admin
git commit -m "Move per-project admin pages under /p/{slug}/admin

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 11: Guardrails when saving project settings

**Files:**
- Create: `src/DocPro.Data/Projects/StorageLocation.cs`, `SettingsGuardMessage.cs`, `SettingsGuardResult.cs`, `IProjectSettingsGuard.cs`, `ProjectSettingsGuard.cs`
- Modify: `src/DocPro.Web/Components/Pages/Admin/AppSettings.razor`, `PublishingSettings.razor`, `src/DocPro.Web/wwwroot/css/admin.css`, `src/DocPro.Web/Program.cs`
- Modify: `src/DocPro.Web/Resources/Components/Pages/Admin/{AppSettings,PublishingSettings}{,.en}.resx`
- Test: `tests/DocPro.Data.IntegrationTests/ProjectSettingsGuardTests.cs`

**Interfaces:**
- Consumes: `IProjectSettingsService` (Task 4), `TestDatabase.ForProject` (Task 4), `Catalogue` (Task 5).
- Produces:
  - `StorageLocation(string Provider, string? RootPath, string? Host, int? Port, string? Username, bool CredentialChanged = false)`
  - `enum SettingsGuardMessage { PublishingAddressLockedByPublishedRecords, PublishingAddressSharedWithAnotherProject, StorageLocationLockedByLinkedFiles, StorageConnectionChangedWithLinkedFiles }`
  - `SettingsGuardResult(IReadOnlyList<SettingsGuardMessage> Blocking, IReadOnlyList<SettingsGuardMessage> Warnings)` with `bool IsBlocked`, `static SettingsGuardResult Clear`
  - `IProjectSettingsGuard.CheckPublishingAsync(string proposedBaseUrl, CancellationToken ct = default) : Task<SettingsGuardResult>`
  - `IProjectSettingsGuard.CheckStorageAsync(StorageLocation proposed, CancellationToken ct = default) : Task<SettingsGuardResult>`
  - CSS class `.admin-alert-warning`.

Rules (spec §6.5):

| Change | Condition | Result |
|---|---|---|
| Omeka base URL differs from the stored one (stored one non-empty) | any record of this project (soft-deleted included) has `ExternalItemId` | Blocking `PublishingAddressLockedByPublishedRecords` |
| proposed base URL equals another project's | — | Warning `PublishingAddressSharedWithAnotherProject` |
| storage provider or root path differs | stored provider non-empty **and** any `DocumentFiles` row in this project | Blocking `StorageLocationLockedByLinkedFiles` |
| host, port, username differ, or a new password was typed | same | Warning `StorageConnectionChangedWithLinkedFiles` |

URL comparison: trim, strip trailing `/`, case-insensitive. Path comparison: trim, `\` → `/`, strip trailing `/` (so `/` and empty are equal); case-insensitive for `LocalDisk`/`Smb`, case-sensitive for `Ftps`/`Sftp`.

- [ ] **Step 1: Write the failing tests**

Create `tests/DocPro.Data.IntegrationTests/ProjectSettingsGuardTests.cs`:

```csharp
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.DataProtection;

namespace DocPro.Data.IntegrationTests;

/// <summary>Spec §6.5: the settings a project's existing records depend on cannot be pulled out from under them.</summary>
public sealed class ProjectSettingsGuardTests(SqlServerFixture sqlServer) : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private ProjectSettingsService _settings = null!;
    private ProjectSettingsGuard _guard = null!;
    private Catalogue _catalogue = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await sqlServer.GetEmptyDatabaseAsync(nameof(ProjectSettingsGuardTests));
        _settings = new ProjectSettingsService(_database, new EphemeralDataProtectionProvider());
        _guard = new ProjectSettingsGuard(_database, _settings);
        _catalogue = await Catalogue.SeedAsync(_database);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_first_publishing_address_is_never_blocked()
    {
        await AddRecordAsync(published: true);

        Assert.False((await _guard.CheckPublishingAsync("https://omeka.example", Ct)).IsBlocked);
    }

    [Fact]
    public async Task The_publishing_address_can_change_while_nothing_is_published()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://old.example", isSecret: false, Ct);
        await AddRecordAsync(published: false);

        Assert.False((await _guard.CheckPublishingAsync("https://new.example", Ct)).IsBlocked);
    }

    [Fact]
    public async Task The_publishing_address_is_locked_once_a_record_is_published()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://old.example", isSecret: false, Ct);
        await AddRecordAsync(published: true);

        var result = await _guard.CheckPublishingAsync("https://new.example", Ct);

        Assert.Equal([SettingsGuardMessage.PublishingAddressLockedByPublishedRecords], result.Blocking);
    }

    [Fact]
    public async Task Re_saving_the_same_address_with_a_trailing_slash_is_not_a_change()
    {
        await _settings.SetAsync("Omeka", "BaseUrl", "https://omeka.example", isSecret: false, Ct);
        await AddRecordAsync(published: true);

        Assert.False((await _guard.CheckPublishingAsync(" https://OMEKA.example/ ", Ct)).IsBlocked);
    }

    [Fact]
    public async Task Sharing_an_address_with_another_project_warns()
    {
        var other = await _database.AddProjectAsync("other");
        await new ProjectSettingsService(_database.ForProject(other), new EphemeralDataProtectionProvider())
            .SetAsync("Omeka", "BaseUrl", "https://omeka.example/", isSecret: false, Ct);

        var result = await _guard.CheckPublishingAsync("https://omeka.example", Ct);

        Assert.False(result.IsBlocked);
        Assert.Equal([SettingsGuardMessage.PublishingAddressSharedWithAnotherProject], result.Warnings);
    }

    [Fact]
    public async Task Storage_can_move_while_no_files_are_linked()
    {
        await StoreFtpsAsync("/scans");

        Assert.False((await _guard.CheckStorageAsync(new StorageLocation("LocalDisk", @"D:\scans", null, null, null), Ct)).IsBlocked);
    }

    [Theory]
    [InlineData("LocalDisk", "/scans")]
    [InlineData("Ftps", "/elsewhere")]
    [InlineData("Ftps", "/Scans")]
    public async Task Storage_provider_or_root_is_locked_once_files_are_linked(string provider, string root)
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var result = await _guard.CheckStorageAsync(new StorageLocation(provider, root, "ftp.example", 21, "scanner"), Ct);

        Assert.Equal([SettingsGuardMessage.StorageLocationLockedByLinkedFiles], result.Blocking);
    }

    /// <summary>Review focus 4: re-saving the same folder with cosmetic differences must not lock the admin out.</summary>
    [Theory]
    [InlineData("/scans/")]
    [InlineData(" /scans ")]
    [InlineData("\\scans")]
    public async Task Trailing_slash_and_whitespace_are_not_a_relocation(string root)
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var result = await _guard.CheckStorageAsync(new StorageLocation("Ftps", root, "ftp.example", 21, "scanner"), Ct);

        Assert.False(result.IsBlocked);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Changing_the_host_or_password_with_files_linked_only_warns()
    {
        await StoreFtpsAsync("/scans");
        await AddFileAsync();

        var hostChange = await _guard.CheckStorageAsync(new StorageLocation("Ftps", "/scans", "ftp2.example", 21, "scanner"), Ct);
        var passwordChange = await _guard.CheckStorageAsync(new StorageLocation("Ftps", "/scans", "ftp.example", 21, "scanner", CredentialChanged: true), Ct);

        Assert.Equal((false, SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles), (hostChange.IsBlocked, hostChange.Warnings.Single()));
        Assert.Equal((false, SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles), (passwordChange.IsBlocked, passwordChange.Warnings.Single()));
    }

    private async Task StoreFtpsAsync(string root)
    {
        await _settings.SetAsync("Storage", "Provider", "Ftps", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsRemoteRootPath", root, isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsHost", "ftp.example", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsPort", "21", isSecret: false, Ct);
        await _settings.SetAsync("Storage", "FtpsUsername", "scanner", isSecret: false, Ct);
    }

    private async Task<Document> AddRecordAsync(bool published)
    {
        var document = Document.CreateDraft("Πρακτικό", _catalogue.Classification, _catalogue.ImportedTemplateId);
        document.RecordCreation(DateTimeOffset.UtcNow, "test");
        if (published)
        {
            document.RecordSyncOutcome("77", SyncState.Synced, "hash", DateTimeOffset.UtcNow);
        }

        await using var db = _database.CreateDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document;
    }

    private async Task AddFileAsync()
    {
        var document = await AddRecordAsync(published: false);
        await using var db = _database.CreateDbContext();
        db.DocumentFiles.Add(new DocumentFile
        {
            DocumentId = document.Id,
            SortOrder = 1,
            StorageProvider = "Ftps",
            RelativePath = "2026/1.jpg",
            FileName = "1.jpg",
            MimeType = "image/jpeg",
        });
        await db.SaveChangesAsync(Ct);
    }
}
```

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectSettingsGuardTests"`
Expected: build FAILS — the guard types do not exist.

- [ ] **Step 2: Implement the guard**

Create `src/DocPro.Data/Projects/StorageLocation.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// Where a project's scans live, as far as the guard cares (spec §6.5). <see cref="RootPath"/> is
/// <c>RootPath</c> for LocalDisk/Smb and the remote root for FTPS/SFTP; host, port and user are
/// null for the file-system providers.
/// </summary>
public sealed record StorageLocation(
    string Provider,
    string? RootPath,
    string? Host,
    int? Port,
    string? Username,
    bool CredentialChanged = false);
```

Create `src/DocPro.Data/Projects/SettingsGuardMessage.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>Codes the settings pages turn into localised text — resx keys have the same names.</summary>
public enum SettingsGuardMessage
{
    PublishingAddressLockedByPublishedRecords,
    PublishingAddressSharedWithAnotherProject,
    StorageLocationLockedByLinkedFiles,
    StorageConnectionChangedWithLinkedFiles,
}
```

Create `src/DocPro.Data/Projects/SettingsGuardResult.cs`:

```csharp
namespace DocPro.Data.Projects;

public sealed record SettingsGuardResult(IReadOnlyList<SettingsGuardMessage> Blocking, IReadOnlyList<SettingsGuardMessage> Warnings)
{
    public static SettingsGuardResult Clear { get; } = new([], []);

    public bool IsBlocked => Blocking.Count > 0;
}
```

Create `src/DocPro.Data/Projects/IProjectSettingsGuard.cs`:

```csharp
namespace DocPro.Data.Projects;

/// <summary>
/// What a settings change would break for the current project's existing records (spec §6.5).
/// Blocking results must stop the save; warnings are shown after it.
/// </summary>
public interface IProjectSettingsGuard
{
    Task<SettingsGuardResult> CheckPublishingAsync(string proposedBaseUrl, CancellationToken cancellationToken = default);

    Task<SettingsGuardResult> CheckStorageAsync(StorageLocation proposed, CancellationToken cancellationToken = default);
}
```

Create `src/DocPro.Data/Projects/ProjectSettingsGuard.cs`:

```csharp
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

public sealed class ProjectSettingsGuard(
    IDbContextFactory<DocProDbContext> dbFactory,
    IProjectSettingsService settings) : IProjectSettingsGuard
{
    public async Task<SettingsGuardResult> CheckPublishingAsync(string proposedBaseUrl, CancellationToken cancellationToken = default)
    {
        var proposed = NormalizeUrl(proposedBaseUrl);
        var current = NormalizeUrl(await settings.GetAsync("Omeka", "BaseUrl", cancellationToken));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        List<SettingsGuardMessage> blocking = [];
        List<SettingsGuardMessage> warnings = [];

        // Soft-deleted records count: their ExternalItemId still names an item on the old instance.
        if (current.Length > 0
            && !string.Equals(current, proposed, StringComparison.OrdinalIgnoreCase)
            && await db.Documents.IgnoreQueryFilters([ProjectScoping.SoftDeleteFilterName]).AnyAsync(d => d.ExternalItemId != null, cancellationToken))
        {
            blocking.Add(SettingsGuardMessage.PublishingAddressLockedByPublishedRecords);
        }

        if (proposed.Length > 0)
        {
            // Cross-project on purpose (spec §4.2): BaseUrl is not a secret, and the warning is the point.
            var currentProjectId = db.CurrentProjectId;
            var otherAddresses = await db.ProjectSettings
                .IgnoreQueryFilters([ProjectScoping.FilterName])
                .Where(s => s.Section == "Omeka" && s.Key == "BaseUrl"
                    && EF.Property<int>(s, ProjectScoping.PropertyName) != currentProjectId)
                .Select(s => s.Value)
                .ToListAsync(cancellationToken);

            if (otherAddresses.Any(a => string.Equals(NormalizeUrl(a), proposed, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add(SettingsGuardMessage.PublishingAddressSharedWithAnotherProject);
            }
        }

        return new SettingsGuardResult(blocking, warnings);
    }

    public async Task<SettingsGuardResult> CheckStorageAsync(StorageLocation proposed, CancellationToken cancellationToken = default)
    {
        var current = await ReadStorageAsync(cancellationToken);
        if (current.Provider.Length == 0)
        {
            return SettingsGuardResult.Clear;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.DocumentFiles.AnyAsync(cancellationToken))
        {
            return SettingsGuardResult.Clear;
        }

        if (!string.Equals(current.Provider, proposed.Provider, StringComparison.Ordinal)
            || !SamePath(current.Provider, current.RootPath, proposed.RootPath))
        {
            return new SettingsGuardResult([SettingsGuardMessage.StorageLocationLockedByLinkedFiles], []);
        }

        var connectionChanged = !string.Equals(current.Host?.Trim(), proposed.Host?.Trim(), StringComparison.OrdinalIgnoreCase)
            || current.Port != proposed.Port
            || !string.Equals(current.Username?.Trim(), proposed.Username?.Trim(), StringComparison.Ordinal)
            || proposed.CredentialChanged;

        return connectionChanged
            ? new SettingsGuardResult([], [SettingsGuardMessage.StorageConnectionChangedWithLinkedFiles])
            : SettingsGuardResult.Clear;
    }

    private async Task<StorageLocation> ReadStorageAsync(CancellationToken cancellationToken)
    {
        var provider = await settings.GetAsync("Storage", "Provider", cancellationToken) ?? string.Empty;
        var (rootKey, hostKey, portKey, userKey) = provider switch
        {
            "Ftps" => ("FtpsRemoteRootPath", "FtpsHost", "FtpsPort", "FtpsUsername"),
            "Sftp" => ("SftpRemoteRootPath", "SftpHost", "SftpPort", "SftpUsername"),
            _ => ("RootPath", (string?)null, (string?)null, (string?)null),
        };

        async Task<string?> Read(string? key) => key is null ? null : await settings.GetAsync("Storage", key, cancellationToken);

        var portRaw = await Read(portKey);
        return new StorageLocation(
            provider,
            await Read(rootKey),
            await Read(hostKey),
            int.TryParse(portRaw, CultureInfo.InvariantCulture, out var port) ? port : null,
            await Read(userKey));
    }

    private static string NormalizeUrl(string? url) => (url ?? string.Empty).Trim().TrimEnd('/');

    /// <summary>Windows shares compare without case; FTP/SFTP servers usually do not.</summary>
    private static bool SamePath(string provider, string? a, string? b) =>
        string.Equals(
            NormalizePath(a),
            NormalizePath(b),
            provider is "LocalDisk" or "Smb" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string NormalizePath(string? path) => (path ?? string.Empty).Trim().Replace('\\', '/').TrimEnd('/');
}
```

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectSettingsGuardTests"`
Expected: PASS (13 test cases).

- [ ] **Step 3: Register and add the warning style**

`src/DocPro.Web/Program.cs`, after `IProjectStatisticsService`:

```csharp
builder.Services.AddScoped<IProjectSettingsGuard, ProjectSettingsGuard>();
```

`src/DocPro.Web/wwwroot/css/admin.css`, directly after the `.admin-alert-success` rule:

```css
.admin-alert-warning {
    --alert-accent: var(--govgr-warning);
    background-color: #fdf1e6;
}
```

- [ ] **Step 4: Wire the guard into the storage page**

In `src/DocPro.Web/Components/Pages/Admin/AppSettings.razor`:

(a) Add `@inject IProjectSettingsGuard SettingsGuard`.

(b) Add a field next to `savedMessage`: `private string? warningMessage;`

(c) Next to the `savedMessage` alert (line ~21) add:

```razor
@if (warningMessage is not null)
{
    <div class="admin-alert admin-alert-warning">@warningMessage</div>
}
```

(d) In `SaveAsync`, set `warningMessage = null;` where `errorMessage` is reset, and insert immediately before the `try` that starts writing settings (`await ProjectSettings.SetAsync("Storage", "Provider", …)`):

```csharp
        var proposed = provider switch
        {
            "Ftps" => new StorageLocation(provider, ftpsRemoteRootPath, ftpsHost, ftpsPort, ftpsUsername, ftpsPasswordInput.Length > 0),
            "Sftp" => new StorageLocation(provider, sftpRemoteRootPath, sftpHost, sftpPort, sftpUsername, sftpPasswordInput.Length > 0),
            _ => new StorageLocation(provider, rootPath, null, null, null),
        };

        var check = await SettingsGuard.CheckStorageAsync(proposed);
        if (check.IsBlocked)
        {
            errorMessage = string.Join(" ", check.Blocking.Select(m => L[m.ToString()].Value));
            return;
        }

        warningMessage = check.Warnings.Count == 0 ? null : string.Join(" ", check.Warnings.Select(m => L[m.ToString()].Value));
```

(e) Resx — `Resources/Components/Pages/Admin/AppSettings.resx`:

```xml
  <data name="StorageLocationLockedByLinkedFiles" xml:space="preserve">
    <value>Ο πάροχος και ο αρχικός φάκελος δεν αλλάζουν: εγγραφές αυτού του έργου έχουν ήδη συνδεδεμένες σαρώσεις εκεί.</value>
  </data>
  <data name="StorageConnectionChangedWithLinkedFiles" xml:space="preserve">
    <value>Τα στοιχεία σύνδεσης άλλαξαν ενώ υπάρχουν συνδεδεμένες σαρώσεις. Βεβαιωθείτε ότι πρόκειται για τον ίδιο διακομιστή — δοκιμάστε τη σύνδεση.</value>
  </data>
```

`AppSettings.en.resx`:

```xml
  <data name="StorageLocationLockedByLinkedFiles" xml:space="preserve">
    <value>The provider and root folder cannot change: records in this project already have scans linked there.</value>
  </data>
  <data name="StorageConnectionChangedWithLinkedFiles" xml:space="preserve">
    <value>The connection details changed while scans are linked. Make sure this is the same server — test the connection.</value>
  </data>
```

- [ ] **Step 5: Wire the guard into the publishing page**

In `src/DocPro.Web/Components/Pages/Admin/PublishingSettings.razor`:

(a) Add `@inject IProjectSettingsGuard SettingsGuard` and `private string? warningMessage;`.

(b) Next to the `errorMessage` alert (line ~20) add:

```razor
@if (warningMessage is not null)
{
    <div class="admin-alert admin-alert-warning">@warningMessage</div>
}
```

(c) In `SaveAsync`, after `testResult = null;` and before `try`, add:

```csharp
        warningMessage = null;
        var check = await SettingsGuard.CheckPublishingAsync(baseUrl);
        if (check.IsBlocked)
        {
            errorMessage = string.Join(" ", check.Blocking.Select(m => L[m.ToString()].Value));
            return;
        }

        warningMessage = check.Warnings.Count == 0 ? null : string.Join(" ", check.Warnings.Select(m => L[m.ToString()].Value));
```

(d) Resx — `PublishingSettings.resx`:

```xml
  <data name="PublishingAddressLockedByPublishedRecords" xml:space="preserve">
    <value>Η διεύθυνση του Omeka S δεν αλλάζει: εγγραφές αυτού του έργου έχουν ήδη δημοσιευτεί εκεί και τα αναγνωριστικά τους ανήκουν σε εκείνη την εγκατάσταση.</value>
  </data>
  <data name="PublishingAddressSharedWithAnotherProject" xml:space="preserve">
    <value>Την ίδια διεύθυνση Omeka S χρησιμοποιεί και άλλο έργο. Ο έλεγχος συμφωνίας θα αναφέρει τα τεκμήρια εκείνου του έργου ως άγνωστα.</value>
  </data>
```

`PublishingSettings.en.resx`:

```xml
  <data name="PublishingAddressLockedByPublishedRecords" xml:space="preserve">
    <value>The Omeka S address cannot change: records in this project are already published there and their ids belong to that installation.</value>
  </data>
  <data name="PublishingAddressSharedWithAnotherProject" xml:space="preserve">
    <value>Another project uses the same Omeka S address. Reconciliation will report that project's items as unknown.</value>
  </data>
```

- [ ] **Step 6: Build and run everything touched**

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj` then `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectSettingsGuardTests"`
Expected: Build succeeded; tests PASS.

- [ ] **Step 7: Commit**

```bash
git add src tests/DocPro.Data.IntegrationTests/ProjectSettingsGuardTests.cs
git commit -m "Guard project storage and Omeka settings that existing records depend on

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 12: Projects admin page and project membership on the Users page

**Files:**
- Create: `src/DocPro.Web/Components/Pages/Admin/Projects.razor`
- Create: `src/DocPro.Web/Resources/Components/Pages/Admin/Projects.resx`, `Projects.en.resx`
- Modify: `src/DocPro.Web/Components/Pages/Admin/Users.razor`, `src/DocPro.Web/Resources/Components/Pages/Admin/Users.resx`, `Users.en.resx`

**Interfaces:**
- Consumes: `IProjectAdministrationService` incl. `GetMembershipsByUserAsync` (Task 7), `ProjectSlug.Suggest` (Task 6), `IUserAdministrationService.ListAsync` (existing).
- Produces: route `/admin/projects` (Administrator only).

The services behind this page are covered by `ProjectAdministrationServiceTests` (Task 7). The page itself has no automated test (the repo has no component-test harness); Step 6 verifies it in the running app.

- [ ] **Step 1: Create the resource files**

Copy `src/DocPro.Web/Resources/Components/Pages/Admin/DocumentTypes.resx` to `Projects.resx` and `DocumentTypes.en.resx` to `Projects.en.resx`, delete every `<data>` element in the copies, and add these (Greek in `Projects.resx`, English in `Projects.en.resx`; each as `<data name="KEY" xml:space="preserve"><value>TEXT</value></data>`):

| Key | Greek (`Projects.resx`) | English (`Projects.en.resx`) |
|---|---|---|
| `Title` | Έργα | Projects |
| `Intro` | Κάθε έργο έχει τη δική του σύνδεση Omeka S, τον δικό του χώρο αποθήκευσης, το δικό του σχήμα και τους δικούς του καταχωρητές. | Each project has its own Omeka S connection, storage, schema and cataloguers. |
| `NewProject` | Νέο έργο | New project |
| `EditFormHeader` | Έργο | Project |
| `NameColumn` | Όνομα | Name |
| `SlugColumn` | Διεύθυνση | Address |
| `SlugHint` | Μόνο πεζά λατινικά, αριθμοί και παύλες. Δεν αλλάζει μετά τη δημιουργία. | Lowercase Latin letters, digits and hyphens only. It cannot change after creation. |
| `StatusColumn` | Κατάσταση | Status |
| `StatusActive` | Ενεργό | Active |
| `StatusInactive` | Ανενεργό | Inactive |
| `MembersColumn` | Καταχωρητές | Cataloguers |
| `DocumentsColumn` | Εγγραφές | Records |
| `SetupColumn` | Ρύθμιση | Setup |
| `SetupStorage` | Αποθήκευση | Storage |
| `SetupOmeka` | Omeka S | Omeka S |
| `SetupSchema` | Σχήμα | Schema |
| `Open` | Άνοιγμα | Open |
| `Edit` | Επεξεργασία | Edit |
| `Deactivate` | Απενεργοποίηση | Deactivate |
| `Activate` | Ενεργοποίηση | Activate |
| `Save` | Αποθήκευση | Save |
| `Cancel` | Άκυρο | Cancel |
| `Empty` | Δεν υπάρχουν έργα ακόμη. | No projects yet. |
| `SavedMessage` | Το έργο αποθηκεύτηκε. | Project saved. |
| `ActivatedMessage` | Το έργο ενεργοποιήθηκε. | Project activated. |
| `DeactivatedMessage` | Το έργο απενεργοποιήθηκε. | Project deactivated. |
| `DeactivateHeader` | Απενεργοποίηση έργου | Deactivate project |
| `DeactivatePrompt` | Απενεργοποίηση του έργου «{0}»; Θα κρυφτεί από τους καταχωρητές και οι δημοσιεύσεις του θα μείνουν σε αναμονή. Δεν διαγράφεται τίποτα. | Deactivate project “{0}”? It will be hidden from cataloguers and its publishing will wait. Nothing is deleted. |
| `NameRequired` | Το όνομα είναι υποχρεωτικό. | The name is required. |
| `SlugInvalid` | Η διεύθυνση επιτρέπει μόνο πεζά λατινικά, αριθμούς και μονές παύλες ανάμεσά τους (έως 100 χαρακτήρες). | The address allows only lowercase Latin letters, digits and single hyphens between them (up to 100 characters). |
| `SlugTaken` | Αυτή τη διεύθυνση τη χρησιμοποιεί ήδη άλλο έργο. | Another project already uses this address. |
| `NotFound` | Το έργο δεν βρέθηκε. | Project not found. |

- [ ] **Step 2: Create the page**

Create `src/DocPro.Web/Components/Pages/Admin/Projects.razor`:

```razor
@page "/admin/projects"
@attribute [Authorize(Roles = DocProRoles.Administrator)]
@rendermode DocProRenderModes.InteractiveServerNoPrerender
@using System.Globalization
@using DocPro.Data.Projects
@inject IProjectAdministrationService ProjectAdministration
@inject IUserAdministrationService UserAdministrationService
@inject NavigationManager NavigationManager
@inject IStringLocalizer<Projects> L

<PageHeader Title="@L["Title"]" Description="@L["Intro"]">
    <Actions>
        <DxButton IconUrl="@IconStatic.Add.Fluent.Regular.Monochrome.Size24" Text="@L["NewProject"]" RenderStyle="ButtonRenderStyle.Primary" Click="@(() => grid.StartEditNewRowAsync())" />
    </Actions>
</PageHeader>

@if (errorMessage is not null)
{
    <div class="admin-alert admin-alert-error">@errorMessage</div>
}

@if (successMessage is not null)
{
    <div class="admin-alert admin-alert-success">@successMessage</div>
}

<DxGrid @ref="grid"
        Data="rows"
        KeyFieldName="@nameof(ProjectRow.Id)"
        EditMode="GridEditMode.PopupEditForm"
        EditFormButtonsVisible="false"
        PopupEditFormHeaderText="@L["EditFormHeader"]"
        PopupEditFormCssClass="admin-edit-popup"
        EditModelSaving="OnEditModelSaving">
    <Columns>
        <DxGridCommandColumn Width="120px" NewButtonVisible="false" DeleteButtonVisible="false">
            <CellDisplayTemplate Context="cellContext">
                @{ var row = (ProjectRow)cellContext.DataItem; }
                <GridAction Kind="GridActionKind.Open" Text="@L["Open"]" Href="@($"/p/{row.Slug}/documents")" />
                <GridAction Kind="GridActionKind.Edit" Text="@L["Edit"]" Click="async () => await cellContext.Grid.StartEditDataItemAsync(row)" />
                @if (row.IsActive)
                {
                    <GridAction Kind="GridActionKind.Disable" Text="@L["Deactivate"]" Click="() => StartDeactivate(row)" />
                }
                else
                {
                    <GridAction Kind="GridActionKind.Enable" Text="@L["Activate"]" Click="() => SetActiveAsync(row, true)" />
                }
            </CellDisplayTemplate>
        </DxGridCommandColumn>
        <DxGridDataColumn FieldName="@nameof(ProjectRow.Name)" Caption="@L["NameColumn"]" />
        <DxGridDataColumn FieldName="@nameof(ProjectRow.Slug)" Caption="@L["SlugColumn"]" />
        <DxGridDataColumn FieldName="@nameof(ProjectRow.IsActive)" Caption="@L["StatusColumn"]" Width="120px" TextAlignment="GridTextAlignment.Left">
            <CellDisplayTemplate Context="cellContext">
                @if (((ProjectRow)cellContext.DataItem).IsActive)
                {
                    <span class="app-badge app-badge-success">@L["StatusActive"]</span>
                }
                else
                {
                    <span class="app-badge app-badge-warning">@L["StatusInactive"]</span>
                }
            </CellDisplayTemplate>
        </DxGridDataColumn>
        <DxGridDataColumn FieldName="@nameof(ProjectRow.MemberCount)" Caption="@L["MembersColumn"]" Width="120px" />
        <DxGridDataColumn FieldName="@nameof(ProjectRow.DocumentCount)" Caption="@L["DocumentsColumn"]" Width="110px" />
        <DxGridDataColumn FieldName="@nameof(ProjectRow.StorageConfigured)" Caption="@L["SetupColumn"]" TextAlignment="GridTextAlignment.Left">
            <CellDisplayTemplate Context="cellContext">
                @{ var row = (ProjectRow)cellContext.DataItem; }
                <span class="@(row.StorageConfigured ? "app-badge app-badge-success" : "app-badge app-badge-danger")">@L["SetupStorage"]</span>
                <span class="@(row.PublishingEnabled ? "app-badge app-badge-success" : "app-badge")">@L["SetupOmeka"]</span>
                @if (row.PublishingEnabled)
                {
                    <span class="@(row.SchemaImported ? "app-badge app-badge-success" : "app-badge app-badge-warning")">@L["SetupSchema"]</span>
                }
            </CellDisplayTemplate>
        </DxGridDataColumn>
    </Columns>
    <EditFormTemplate Context="editFormContext">
        @{
            var model = (ProjectRow)editFormContext.EditModel;
            var isNew = editFormContext.DataItem is null;
        }
        <DxFormLayout CssClass="admin-edit-form">
            <DxFormLayoutItem Caption="@L["NameColumn"]" ColSpanMd="12">
                <DxTextBox Text="@model.Name"
                           TextChanged="@((string value) => OnNameChanged(model, value, isNew))"
                           BindValueMode="BindValueMode.OnInput" />
            </DxFormLayoutItem>
            <DxFormLayoutItem Caption="@L["SlugColumn"]" ColSpanMd="12">
                @* Fixed once created: links and bookmarks into the project must never break. *@
                <DxTextBox Text="@model.Slug"
                           TextChanged="@((string value) => { model.Slug = value; model.SlugEdited = true; })"
                           ReadOnly="@(!isNew)" />
                <small>@L["SlugHint"]</small>
            </DxFormLayoutItem>
            <DxFormLayoutItem Caption="@L["MembersColumn"]" ColSpanMd="12">
                <DxTagBox Data="cataloguers"
                          TData="UserOption"
                          TValue="string"
                          TextFieldName="@nameof(UserOption.Display)"
                          ValueFieldName="@nameof(UserOption.Id)"
                          @bind-Values="model.MemberIds" />
            </DxFormLayoutItem>
            <DxFormLayoutItem ColSpanMd="12">
                <div class="admin-edit-form-buttons">
                    <DxButton IconUrl="@IconStatic.CheckmarkCircle.Fluent.Regular.Monochrome.Size24" Text="@L["Save"]" RenderStyle="ButtonRenderStyle.Primary" Click="@(() => grid.SaveChangesAsync())" />
                    <DxButton IconUrl="@IconStatic.Cancel.Fluent.Regular.Monochrome.Size24" Text="@L["Cancel"]" RenderStyle="ButtonRenderStyle.Secondary" Click="@(() => grid.CancelEditAsync())" />
                </div>
            </DxFormLayoutItem>
        </DxFormLayout>
    </EditFormTemplate>
    <EmptyDataAreaTemplate>
        <GridEmptyState Loading="!loaded" Text="@L["Empty"]">
            <Actions>
                <DxButton IconUrl="@IconStatic.Add.Fluent.Regular.Monochrome.Size24" Text="@L["NewProject"]" RenderStyle="ButtonRenderStyle.Primary" Click="@(() => grid.StartEditNewRowAsync())" />
            </Actions>
        </GridEmptyState>
    </EmptyDataAreaTemplate>
</DxGrid>

<DxPopup @bind-Visible="deactivateVisible"
         HeaderText="@L["DeactivateHeader"]"
         ShowFooter="true"
         Width="32rem">
    <BodyContentTemplate>
        @if (deactivating is not null)
        {
            <p>@string.Format(CultureInfo.CurrentCulture, L["DeactivatePrompt"], deactivating.Name)</p>
        }
    </BodyContentTemplate>
    <FooterContentTemplate>
        <DxButton IconUrl="@IconStatic.Lock.Fluent.Regular.Monochrome.Size24" Text="@L["Deactivate"]" RenderStyle="ButtonRenderStyle.Danger" Click="ConfirmDeactivateAsync" />
        <DxButton IconUrl="@IconStatic.Cancel.Fluent.Regular.Monochrome.Size24" Text="@L["Cancel"]" RenderStyle="ButtonRenderStyle.Secondary" Click="@(() => deactivateVisible = false)" />
    </FooterContentTemplate>
</DxPopup>

@code {
    /// <summary>Grid-facing, settable copy of <see cref="ProjectOverview"/> — DevExpress's edit form needs settable properties.</summary>
    public sealed class ProjectRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public int MemberCount { get; set; }
        public int DocumentCount { get; set; }
        public bool StorageConfigured { get; set; }
        public bool PublishingEnabled { get; set; }
        public bool SchemaImported { get; set; }
        public IEnumerable<string> MemberIds { get; set; } = [];

        /// <summary>Once the admin types in the slug box, the name stops overwriting it.</summary>
        public bool SlugEdited { get; set; }
    }

    private sealed record UserOption(string Id, string Display);

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    private IGrid grid = null!;
    private bool loaded;
    private List<ProjectRow> rows = [];
    private IReadOnlyList<UserOption> cataloguers = [];
    private string? currentUserName;
    private string? errorMessage;
    private string? successMessage;
    private bool deactivateVisible;
    private ProjectRow? deactivating;

    protected override async Task OnInitializedAsync()
    {
        if (AuthenticationStateTask is not null)
        {
            currentUserName = (await AuthenticationStateTask).User.Identity?.Name;
        }

        await ReloadAsync();
        loaded = true;
    }

    private async Task ReloadAsync()
    {
        var users = await UserAdministrationService.ListAsync();
        cataloguers =
        [
            .. users
                .Where(u => string.Equals(u.Role, DocProRoles.Cataloguer, StringComparison.Ordinal))
                .Select(u => new UserOption(u.Id, string.IsNullOrWhiteSpace(u.DisplayName) ? u.Email : $"{u.DisplayName} ({u.Email})")),
        ];

        var memberships = await ProjectAdministration.GetMembershipsByUserAsync();
        var membersByProject = memberships
            .SelectMany(m => m.Value.Select(projectId => (projectId, userId: m.Key)))
            .ToLookup(x => x.projectId, x => x.userId);

        rows =
        [
            .. (await ProjectAdministration.ListAsync()).Select(p => new ProjectRow
            {
                Id = p.Id,
                Name = p.Name,
                Slug = p.Slug,
                IsActive = p.IsActive,
                MemberCount = p.MemberCount,
                DocumentCount = p.DocumentCount,
                StorageConfigured = p.StorageConfigured,
                PublishingEnabled = p.PublishingEnabled,
                SchemaImported = p.SchemaImported,
                MemberIds = [.. membersByProject[p.Id]],
                SlugEdited = true,
            }),
        ];
    }

    private static void OnNameChanged(ProjectRow model, string value, bool isNew)
    {
        model.Name = value;
        if (isNew && !model.SlugEdited)
        {
            model.Slug = ProjectSlug.Suggest(value);
        }
    }

    private async Task OnEditModelSaving(GridEditModelSavingEventArgs e)
    {
        var model = (ProjectRow)e.EditModel;
        errorMessage = null;
        successMessage = null;

        var result = e.IsNew
            ? await ProjectAdministration.CreateAsync(model.Name, model.Slug.Trim(), currentUserName)
            : await ProjectAdministration.RenameAsync(((ProjectRow)e.DataItem!).Id, model.Name);

        if (!result.Succeeded)
        {
            errorMessage = L[result.Error.ToString()];
            e.Cancel = true;
            return;
        }

        await ProjectAdministration.SetMembersAsync(result.ProjectId!.Value, [.. model.MemberIds]);

        if (e.IsNew)
        {
            // Spec §6.1: a new project's first stop is its storage.
            NavigationManager.NavigateTo($"/p/{model.Slug.Trim()}/admin/storage");
            return;
        }

        successMessage = L["SavedMessage"];
        await ReloadAsync();
    }

    private void StartDeactivate(ProjectRow row)
    {
        deactivating = row;
        deactivateVisible = true;
    }

    private async Task ConfirmDeactivateAsync()
    {
        deactivateVisible = false;
        if (deactivating is not null)
        {
            await SetActiveAsync(deactivating, false);
        }
    }

    private async Task SetActiveAsync(ProjectRow row, bool isActive)
    {
        errorMessage = null;
        successMessage = null;

        var result = await ProjectAdministration.SetActiveAsync(row.Id, isActive);
        if (!result.Succeeded)
        {
            errorMessage = L[result.Error.ToString()];
            return;
        }

        successMessage = isActive ? L["ActivatedMessage"] : L["DeactivatedMessage"];
        await ReloadAsync();
    }
}
```

`ProjectRow.Name` defaults to empty, so a new row's `CreateAsync` with an untouched name returns `NameRequired` and the page shows the localised message.

- [ ] **Step 3: Add projects to the Users page**

In `src/DocPro.Web/Components/Pages/Admin/Users.razor`:

(a) Add `@using DocPro.Data.Projects` and `@inject IProjectAdministrationService ProjectAdministration`.

(b) In `UserRow` add:

```csharp
        public IEnumerable<int> ProjectIds { get; set; } = [];
```

(c) Add next to `RoleOption`: `private sealed record ProjectOption(int Id, string Name);` and a field `private IReadOnlyList<ProjectOption> projectOptions = [];`.

(d) Add a column after the Role column:

```razor
        <DxGridDataColumn Caption="@L["ProjectsColumn"]">
            <CellDisplayTemplate Context="cellContext">
                @{ var row = (UserRow)cellContext.DataItem; }
                @if (string.Equals(row.Role, DocProRoles.Administrator, StringComparison.Ordinal))
                {
                    <span>@L["AllProjects"]</span>
                }
                else
                {
                    <span>@string.Join(", ", projectOptions.Where(p => row.ProjectIds.Contains(p.Id)).Select(p => p.Name))</span>
                }
            </CellDisplayTemplate>
        </DxGridDataColumn>
```

(e) In the edit form, after the Role item:

```razor
            @if (string.Equals(model.Role, DocProRoles.Cataloguer, StringComparison.Ordinal))
            {
                <DxFormLayoutItem Caption="@L["ProjectsColumn"]" ColSpanMd="12">
                    <DxTagBox Data="projectOptions"
                              TData="ProjectOption"
                              TValue="int"
                              TextFieldName="@nameof(ProjectOption.Name)"
                              ValueFieldName="@nameof(ProjectOption.Id)"
                              @bind-Values="model.ProjectIds" />
                </DxFormLayoutItem>
            }
```

(f) Replace `ReloadAsync` with:

```csharp
    private async Task ReloadAsync()
    {
        projectOptions = [.. (await ProjectAdministration.ListAsync()).Select(p => new ProjectOption(p.Id, p.Name))];
        var memberships = await ProjectAdministration.GetMembershipsByUserAsync();
        var users = await UserAdministrationService.ListAsync();
        rows =
        [
            .. users.Select(u => new UserRow
            {
                Id = u.Id,
                Email = u.Email,
                DisplayName = u.DisplayName,
                Role = u.Role.Length == 0 ? DocProRoles.Cataloguer : u.Role,
                IsDisabled = u.IsDisabled,
                ProjectIds = memberships.TryGetValue(u.Id, out var projectIds) ? projectIds : [],
            })
        ];
    }
```

(g) In `OnEditModelSaving`, between the `if (!result.Succeeded) { … }` block and `successMessage = …`, insert:

```csharp
        // Administrators are never members — the role opens every project (spec §1.1).
        var userId = e.IsNew
            ? (await UserAdministrationService.ListAsync()).Single(u => string.Equals(u.Email, model.Email.Trim(), StringComparison.OrdinalIgnoreCase)).Id
            : ((UserRow)e.DataItem!).Id;
        await ProjectAdministration.SetProjectsOfUserAsync(
            userId,
            string.Equals(model.Role, DocProRoles.Cataloguer, StringComparison.Ordinal) ? [.. model.ProjectIds] : []);
```

(h) Resx — `Users.resx`:

```xml
  <data name="ProjectsColumn" xml:space="preserve">
    <value>Έργα</value>
  </data>
  <data name="AllProjects" xml:space="preserve">
    <value>Όλα τα έργα</value>
  </data>
```

`Users.en.resx`:

```xml
  <data name="ProjectsColumn" xml:space="preserve">
    <value>Projects</value>
  </data>
  <data name="AllProjects" xml:space="preserve">
    <value>All projects</value>
  </data>
```

- [ ] **Step 4: Build**

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj`
Expected: Build succeeded. If `DxTagBox` rejects `@bind-Values` for `IEnumerable<int>`, check the component's `Values` parameter type with the `dx-blazor` docs (`devexpress_docs_search` "DxTagBox Values") and match the property type to it — do not switch to a different component.

- [ ] **Step 5: Run the service tests again**

Run: `dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj --filter-class "*ProjectAdministrationServiceTests"`
Expected: PASS.

- [ ] **Step 6: Verify in the running app**

With the `run-docpro-web` skill, as administrator (navigate to `/admin/projects` directly; the menu link arrives in Task 13):
1. Create "Αρχείο Τύπου" — the slug box fills with `archeio-typou` while typing the name; Save lands on `/p/archeio-typou/admin/storage`.
2. Back on `/admin/projects`, the new project shows Storage ✗; set LocalDisk storage on its storage page and the badge turns ✓.
3. Try to create another project with slug `archeio-typou` — the page shows the "already uses this address" message.
4. On `/admin/users`, create a Cataloguer assigned only to the new project; the Projects column shows its name.
5. Deactivate the new project (confirm dialog), then activate it again.

- [ ] **Step 7: Commit**

```bash
git add src/DocPro.Web
git commit -m "Add the Projects admin page and project membership on Users

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 13: Project picker, navigation menu and inactive-project banner

**Files:**
- Create: `src/DocPro.Web/Components/Layout/LayoutProject.cs`, `src/DocPro.Web/Components/Projects/ProjectBanner.razor`
- Create: `src/DocPro.Web/Resources/Components/Projects/ProjectBanner.resx`, `ProjectBanner.en.resx`
- Modify: `src/DocPro.Web/Components/Pages/Home.razor`, `Home.razor.css`, `src/DocPro.Web/Components/Layout/NavMenu.razor`, `NavMenu.razor.css`, `src/DocPro.Web/Components/Layout/MainLayout.razor`, `src/DocPro.Web/Program.cs`
- Modify: `src/DocPro.Web/Resources/Components/Pages/Home{,.en}.resx`, `src/DocPro.Web/Resources/Components/Layout/NavMenu{,.en}.resx`
- Test: `tests/DocPro.Web.Tests/LayoutProjectTests.cs`

**Interfaces:**
- Consumes: `IProjectAccess` (`GetLandingAsync`, `ListAccessibleAsync`, `FindAccessibleAsync`), `IProjectStatisticsService`, `IProjectSettingsService`, `IProjectContext`.
- Produces:
  - `LayoutProject` (scoped, `internal sealed`): `Task<LayoutProjectState?> GetAsync(ClaimsPrincipal user)`; `static string? SlugOf(string baseRelativePath)`.
  - `LayoutProjectState(ProjectSummary Project, bool PublishingEnabled)` record.
  - Routes on `Home.razor`: `/` (lands in a project when it can) and `/projects` (always the picker).

The layout and menu render statically (per-page interactivity), once per navigation, in the HTTP request's scope. `LayoutProject` reads the slug from the URL, checks access in a child scope (its own `IProjectContext` and contexts — the layout renders concurrently with the page) and caches the answer for the request so `NavMenu` and `ProjectBanner` share one lookup.

- [ ] **Step 1: Write the failing slug-parsing tests**

Create `tests/DocPro.Web.Tests/LayoutProjectTests.cs`:

```csharp
using DocPro.Web.Components.Layout;

namespace DocPro.Web.Tests;

public sealed class LayoutProjectTests
{
    [Theory]
    [InlineData("p/archive/documents", "archive")]
    [InlineData("p/archive/admin/storage", "archive")]
    [InlineData("p/archive", "archive")]
    [InlineData("p/archive?status=Draft", "archive")]
    [InlineData("p/archive#top", "archive")]
    [InlineData("p/", null)]
    [InlineData("projects", null)]
    [InlineData("admin/users", null)]
    [InlineData("", null)]
    [InlineData("pp/archive", null)]
    public void Reads_the_project_slug_from_the_address(string path, string? expected)
    {
        Assert.Equal(expected, LayoutProject.SlugOf(path));
    }
}
```

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj --filter-class "*LayoutProjectTests"`
Expected: build FAILS — `LayoutProject` does not exist.

- [ ] **Step 2: Implement `LayoutProject`**

Create `src/DocPro.Web/Components/Layout/LayoutProject.cs`:

```csharp
using System.Security.Claims;
using DocPro.Data.Projects;
using Microsoft.AspNetCore.Components;

namespace DocPro.Web.Components.Layout;

internal sealed record LayoutProjectState(ProjectSummary Project, bool PublishingEnabled);

/// <summary>
/// The project the current address points into, for the statically rendered layout (menu, banner).
/// Scoped to the request and cached, so the menu and the banner share one lookup.
/// </summary>
internal sealed class LayoutProject(NavigationManager navigation, IServiceScopeFactory scopeFactory)
{
    private Task<LayoutProjectState?>? _state;

    public Task<LayoutProjectState?> GetAsync(ClaimsPrincipal user) => _state ??= LoadAsync(user);

    /// <summary>"p/{slug}/…" → slug; anything else → null.</summary>
    internal static string? SlugOf(string baseRelativePath)
    {
        var path = baseRelativePath.Split('?', '#')[0];
        if (!path.StartsWith("p/", StringComparison.Ordinal))
        {
            return null;
        }

        var rest = path[2..];
        var end = rest.IndexOf('/', StringComparison.Ordinal);
        var slug = end < 0 ? rest : rest[..end];
        return slug.Length == 0 ? null : Uri.UnescapeDataString(slug);
    }

    private async Task<LayoutProjectState?> LoadAsync(ClaimsPrincipal user)
    {
        if (SlugOf(navigation.ToBaseRelativePath(navigation.Uri)) is not { } slug)
        {
            return null;
        }

        // Its own scope, so its own IProjectContext and contexts: the renderer runs the layout's
        // OnInitializedAsync concurrently with the page's (see the comment NavMenu has always had).
        await using var scope = scopeFactory.CreateAsyncScope();
        var project = await scope.ServiceProvider.GetRequiredService<IProjectAccess>().FindAccessibleAsync(user, slug);
        if (project is null)
        {
            return null;
        }

        scope.ServiceProvider.GetRequiredService<IProjectContext>().Set(project.Id);
        var enabled = await scope.ServiceProvider.GetRequiredService<IProjectSettingsService>().GetAsync("Omeka", "Enabled");
        return new LayoutProjectState(project, string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase));
    }
}
```

Register in `src/DocPro.Web/Program.cs` after `ProjectPageGate`:

```csharp
builder.Services.AddScoped<DocPro.Web.Components.Layout.LayoutProject>();
```

Run: `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj --filter-class "*LayoutProjectTests"`
Expected: PASS (10 cases).

- [ ] **Step 3: Rewrite `NavMenu.razor`**

Replace the whole of `src/DocPro.Web/Components/Layout/NavMenu.razor` with (the third `<AuthorizeView>`, the user dropdown, is unchanged from today):

```razor
@implements IDisposable

@inject NavigationManager NavigationManager
@inject LayoutProject LayoutProject
@inject IStringLocalizer<NavMenu> L

<nav class="app-nav">
    <AuthorizeView>
        <Authorized>
            @if (current is not null)
            {
                <span class="app-nav-project" title="@current.Project.Name">@current.Project.Name</span>
                <NavLink class="app-nav-link" href="@($"p/{current.Project.Slug}/documents")" Match="NavLinkMatch.All">
                    @L["DocumentsLink"]
                </NavLink>
                <NavLink class="app-nav-link" href="@($"p/{current.Project.Slug}/documents/new")">
                    @L["NewDocumentLink"]
                </NavLink>
                <NavLink class="app-nav-link" href="projects">@L["ChangeProjectLink"]</NavLink>
            }
            else
            {
                <NavLink class="app-nav-link" href="projects">@L["ProjectsLink"]</NavLink>
            }
        </Authorized>
    </AuthorizeView>
    <AuthorizeView Roles="@DocProRoles.Administrator">
        <Authorized>
            @*
              <details> gives a keyboard-accessible dropdown with no JavaScript, which matters
              because the layout renders statically — only the pages opt into InteractiveServer.
              The shared name keeps one open at a time; NavMenu.razor.js only adds closing on an
              outside click, Escape and navigation.
            *@
            @if (current is not null)
            {
                var projectAdmin = $"p/{current.Project.Slug}/admin";
                <details class="app-nav-group" name="app-nav">
                    <summary class="app-nav-link">@L["ProjectSettingsGroup"]</summary>
                    <div class="app-nav-dropdown">
                        <NavLink class="app-nav-link" href="@($"{projectAdmin}/fields")">@L["FieldsLink"]</NavLink>
                        <NavLink class="app-nav-link" href="@($"{projectAdmin}/vocabularies")">@L["VocabulariesLink"]</NavLink>
                        <NavLink class="app-nav-link" href="@($"{projectAdmin}/categories")">@L["CategoriesLink"]</NavLink>
                        <NavLink class="app-nav-link" href="@($"{projectAdmin}/document-types")">@L["DocumentTypesLink"]</NavLink>
                        <NavLink class="app-nav-link" href="@($"{projectAdmin}/storage")">@L["StorageLink"]</NavLink>
                        @if (!current.PublishingEnabled)
                        {
                            @* The one publishing link that survives Disabled: without it there is no way
                               left to switch Omeka on for this project (§6.4 step 1 lives on that page). *@
                            <NavLink class="app-nav-link" href="@($"{projectAdmin}/publishing")">@L["PublishingGroup"]</NavLink>
                        }
                    </div>
                </details>
                @if (current.PublishingEnabled)
                {
                    @* PLAN.md §6.2: while Omeka is Disabled the publishing menu disappears entirely. *@
                    <details class="app-nav-group" name="app-nav">
                        <summary class="app-nav-link">@L["PublishingGroup"]</summary>
                        <div class="app-nav-dropdown">
                            <NavLink class="app-nav-link" href="@($"{projectAdmin}/publishing")">@L["PublishingLink"]</NavLink>
                            <NavLink class="app-nav-link" href="@($"{projectAdmin}/sync")">@L["SyncLink"]</NavLink>
                        </div>
                    </details>
                }
            }
            <details class="app-nav-group" name="app-nav">
                <summary class="app-nav-link">@L["SystemGroup"]</summary>
                <div class="app-nav-dropdown">
                    <NavLink class="app-nav-link" href="admin/projects">@L["ProjectsAdminLink"]</NavLink>
                    <NavLink class="app-nav-link" href="admin/users">@L["UsersLink"]</NavLink>
                    <NavLink class="app-nav-link" href="admin/shortcuts">@L["ShortcutsLink"]</NavLink>
                </div>
            </details>
        </Authorized>
    </AuthorizeView>
    <AuthorizeView>
        <Authorized>
            <details class="app-nav-group app-nav-group-end" name="app-nav">
                <summary class="app-nav-link">
                    @* Inline SVG rather than an emoji: emoji render differently on every OS, and currentColor
                       keeps the glyph white on the blue bar. The icon library has no person glyph. *@
                    <svg class="app-nav-avatar" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
                        <circle cx="10" cy="6.5" r="3.5" fill="none" stroke="currentColor" stroke-width="1.5" />
                        <path d="M3.5 17c0-3.3 2.9-5.5 6.5-5.5s6.5 2.2 6.5 5.5" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" />
                    </svg>
                    <span class="app-nav-username">@context.User.Identity?.Name</span>
                </summary>
                <div class="app-nav-dropdown">
                    <NavLink class="app-nav-link" href="Account/Manage">@L["ManageAccountLink"]</NavLink>
                    <form action="Account/Logout" method="post">
                        <AntiforgeryToken />
                        <input type="hidden" name="ReturnUrl" value="@currentUrl" />
                        <button type="submit" class="app-nav-link app-nav-button">
                            @L["LogOut"]
                        </button>
                    </form>
                </div>
            </details>
        </Authorized>
        <NotAuthorized>
            <NavLink class="app-nav-link" href="Account/Login">
                @L["LogIn"]
            </NavLink>
        </NotAuthorized>
    </AuthorizeView>
</nav>

@code {
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    private string? currentUrl;
    private LayoutProjectState? current;

    protected override void OnInitialized()
    {
        currentUrl = NavigationManager.ToBaseRelativePath(NavigationManager.Uri);
        NavigationManager.LocationChanged += OnLocationChanged;
    }

    protected override async Task OnInitializedAsync()
    {
        // The header renders on every page, the login page included; an anonymous visitor never
        // turns a database outage into a broken layout.
        if (AuthenticationStateTask is null)
        {
            return;
        }

        var user = (await AuthenticationStateTask).User;
        if (user.Identity?.IsAuthenticated == true)
        {
            current = await LayoutProject.GetAsync(user);
        }
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        currentUrl = NavigationManager.ToBaseRelativePath(e.Location);
        StateHasChanged();
    }

    public void Dispose() => NavigationManager.LocationChanged -= OnLocationChanged;
}
```

Add to `src/DocPro.Web/Components/Layout/NavMenu.razor.css`:

```css
.app-nav-project {
    max-width: 16rem;
    overflow: hidden;
    padding: 0 0.75rem;
    font-weight: 600;
    white-space: nowrap;
    text-overflow: ellipsis;
    color: inherit;
}
```

- [ ] **Step 4: NavMenu resources**

In `Resources/Components/Layout/NavMenu.resx` remove `ConfigurationGroup` and `SettingsLink`, and add:

```xml
  <data name="ChangeProjectLink" xml:space="preserve">
    <value>Αλλαγή έργου</value>
  </data>
  <data name="ProjectsLink" xml:space="preserve">
    <value>Έργα</value>
  </data>
  <data name="ProjectSettingsGroup" xml:space="preserve">
    <value>Ρυθμίσεις έργου</value>
  </data>
  <data name="StorageLink" xml:space="preserve">
    <value>Αποθήκευση</value>
  </data>
  <data name="SystemGroup" xml:space="preserve">
    <value>Σύστημα</value>
  </data>
  <data name="ProjectsAdminLink" xml:space="preserve">
    <value>Έργα</value>
  </data>
```

In `NavMenu.en.resx` remove the same two keys and add `ChangeProjectLink` = "Change project", `ProjectsLink` = "Projects", `ProjectSettingsGroup` = "Project settings", `StorageLink` = "Storage", `SystemGroup` = "System", `ProjectsAdminLink` = "Projects".

- [ ] **Step 5: The inactive-project banner**

Create `src/DocPro.Web/Components/Projects/ProjectBanner.razor`:

```razor
@inject LayoutProject LayoutProject
@inject IStringLocalizer<ProjectBanner> L

@* Spec §7: an administrator may open an inactive project; nobody else can reach this. *@
@if (state is { Project.IsActive: false })
{
    <div class="admin-alert admin-alert-warning">@L["InactiveProject"]</div>
}

@code {
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    private LayoutProjectState? state;

    protected override async Task OnInitializedAsync()
    {
        if (AuthenticationStateTask is null)
        {
            return;
        }

        var user = (await AuthenticationStateTask).User;
        if (user.Identity?.IsAuthenticated == true)
        {
            state = await LayoutProject.GetAsync(user);
        }
    }
}
```

Create `src/DocPro.Web/Resources/Components/Projects/ProjectBanner.resx` (copy the header of any existing resx, e.g. `Resources/Components/Pages/NotFound.resx`, keep no `<data>` from it) with:

```xml
  <data name="InactiveProject" xml:space="preserve">
    <value>Αυτό το έργο είναι ανενεργό. Οι δημοσιεύσεις μπαίνουν σε αναμονή και θα σταλούν όταν ενεργοποιηθεί ξανά.</value>
  </data>
```

and `ProjectBanner.en.resx` with `InactiveProject` = "This project is inactive. Publishing is queued and will be sent once it is reactivated."

In `src/DocPro.Web/Components/Layout/MainLayout.razor` change

```razor
        <article class="content">
            @Body
        </article>
```

to

```razor
        <article class="content">
            <ProjectBanner />
            @Body
        </article>
```

and add `@using DocPro.Web.Components.Projects` at the top if `_Imports.razor` is not picked up by the layout (it is, from Task 9 — check only if the build complains).

- [ ] **Step 6: The project picker on `Home.razor`**

Replace `src/DocPro.Web/Components/Pages/Home.razor` with:

```razor
@page "/"
@page "/projects"
@using DocPro.Data.Projects
@inject IProjectAccess ProjectAccess
@inject IProjectStatisticsService ProjectStatistics
@inject NavigationManager NavigationManager
@inject IStringLocalizer<Home> L

<PageHeader Title="@L["Heading"]" TabTitle="@L["Title"]" Description="@L["Description"]" />

@*
  Static SSR, like the layout: read once per visit, and the cards are plain links so they work
  before any circuit exists. "/" lands straight in a project when there is an obvious one (spec
  §5.6); "/projects" — the header's "Change project" — always shows the cards.
*@
<AuthorizeView>
    <Authorized>
        @if (projects.Count == 0)
        {
            <div class="admin-alert">@L["NoProjects"]</div>
        }
        <div class="home-cards">
            @foreach (var project in projects)
            {
                var stats = statistics.GetValueOrDefault(project.Id) ?? new ProjectStatistics(0, 0, 0);
                <a class="@(project.IsActive ? "home-card" : "home-card home-card-muted")" href="@($"p/{project.Slug}/documents")">
                    <span class="home-card-title">@project.Name</span>
                    <span class="home-card-count">@stats.DocumentCount</span>
                    <span class="home-card-text">@L["ProjectCardText", stats.DraftCount]</span>
                    @if (!project.IsActive)
                    {
                        <span class="app-badge app-badge-warning">@L["Inactive"]</span>
                    }
                    @if (isAdministrator && stats.FailedSyncCount > 0)
                    {
                        <span class="app-badge app-badge-danger">@L["FailedSyncs", stats.FailedSyncCount]</span>
                    }
                </a>
            }
        </div>
    </Authorized>
    <NotAuthorized>
        <div class="home-cards">
            <a class="home-card home-card-primary" href="Account/Login">
                <span class="home-card-title">@L["LogInCard"]</span>
                <span class="home-card-text">@L["LogInCardText"]</span>
            </a>
        </div>
    </NotAuthorized>
</AuthorizeView>

@code {
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    private IReadOnlyList<ProjectSummary> projects = [];
    private IReadOnlyDictionary<int, ProjectStatistics> statistics = new Dictionary<int, ProjectStatistics>();
    private bool isAdministrator;

    protected override async Task OnInitializedAsync()
    {
        if (AuthenticationStateTask is null)
        {
            return;
        }

        var user = (await AuthenticationStateTask).User;
        if (user.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var path = NavigationManager.ToBaseRelativePath(NavigationManager.Uri).Split('?', '#')[0];
        if (path.Length == 0 && await ProjectAccess.GetLandingAsync(user) is { } landing)
        {
            NavigationManager.NavigateTo($"p/{landing.Slug}/documents");
            return;
        }

        isAdministrator = user.IsInRole(DocProRoles.Administrator);
        projects = await ProjectAccess.ListAccessibleAsync(user);
        statistics = await ProjectStatistics.GetAsync([.. projects.Select(p => p.Id)]);
    }
}
```

Add to `src/DocPro.Web/Components/Pages/Home.razor.css`:

```css
.home-card-muted {
    border-top-color: var(--govgr-border);
    opacity: 0.8;
}
```

Home resources — in `Home.resx` remove `DocumentsCard`, `DocumentsCardText`, `DraftsCard`, `DraftsCardText`, `NewDocumentCard`, `NewDocumentCardText`, `FailedSyncCard`, `FailedSyncCardText`, `FailedSyncCardNone`; change `Description` to `Επιλέξτε το έργο στο οποίο θα εργαστείτε.`; add:

```xml
  <data name="NoProjects" xml:space="preserve">
    <value>Δεν σας έχει ανατεθεί ακόμη κανένα έργο. Επικοινωνήστε με τον διαχειριστή.</value>
  </data>
  <data name="ProjectCardText" xml:space="preserve">
    <value>εγγραφές · {0} πρόχειρες</value>
  </data>
  <data name="Inactive" xml:space="preserve">
    <value>Ανενεργό</value>
  </data>
  <data name="FailedSyncs" xml:space="preserve">
    <value>{0} αποτυχημένοι συγχρονισμοί</value>
  </data>
```

In `Home.en.resx` make the same removals, set `Description` = "Choose the project to work in.", and add `NoProjects` = "You have not been assigned to a project yet. Please contact the administrator.", `ProjectCardText` = "records · {0} drafts", `Inactive` = "Inactive", `FailedSyncs` = "{0} failed syncs".

- [ ] **Step 7: Build and run the web tests**

Run: `dotnet build src/DocPro.Web/DocPro.Web.csproj` then `dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj`
Expected: Build succeeded; tests PASS.

- [ ] **Step 8: Verify in the running app**

With the `run-docpro-web` skill:
1. As the Cataloguer created in Task 12 (one project): signing in lands on `/p/archeio-typou/documents`; the header shows the project name, Documents, New, Change project; there is no admin menu. `/p/default/documents` shows not-found.
2. As administrator with no last project: `/` shows the cards (Default, Αρχείο Τύπου). Open Αρχείο Τύπου; sign out and in again — `/` now lands in Αρχείο Τύπου. "Change project" shows the cards again without redirecting.
3. As administrator inside a project: "Project settings" lists Fields, Vocabularies, Categories, Document types, Storage (and Publishing while Omeka is off); "System" lists Projects, Users, Shortcuts.
4. Deactivate Αρχείο Τύπου on `/admin/projects`: the Cataloguer's next click shows not-found; the administrator opening it sees the inactive banner; its card is muted with an "Inactive" badge.

- [ ] **Step 9: Commit**

```bash
git add src/DocPro.Web tests/DocPro.Web.Tests
git commit -m "Add the project picker, project-aware menu and inactive-project banner

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 14: Documentation and full verification

**Files:**
- Modify: `PLAN.md` (§2 decision log), `docs/data-model.md`

**Interfaces:** none.

- [ ] **Step 1: Update the decision log in `PLAN.md`**

In the table of §2 «Αποφάσεις», replace the rows for D1, D7, D14, D16 with:

```markdown
| D1 | **Single-tenant ανά πελάτη, με έργα μέσα του.** Ένα deployment ανά πελάτη· μέσα του N έργα (D18) | Χωρίς απομόνωση μεταξύ πελατών. Τα έργα απομονώνονται με ProjectId + query filter + σύνθετα FK, όχι με ξεχωριστή βάση |
| D7 | **Η δημοσίευση είναι προαιρετική ανά έργο** (`IPublishingTarget`, μπορεί να είναι κανένα) | Δεν θα έχουν όλα τα έργα Omeka. Το προϊόν πουλιέται και σκέτο |
| D14 | **Δύο ρόλοι: Καταχωρητής + Administrator, και ανάθεση καταχωρητών σε έργα. Καμία διαδικασία έγκρισης** | Ο Administrator βλέπει όλα τα έργα· ο καταχωρητής μόνο όσα του έχουν ανατεθεί. Ο ποιοτικός έλεγχος γίνεται μηχανικός (§4.4) |
| D16 | **Ο καταχωρητής βλέπει και επεξεργάζεται όλες τις εγγραφές των έργων του** | Μικρές ομάδες, μηδενική τριβή. Soft delete + temporal table καλύπτουν το ρίσκο |
```

In the D12 row change the opening "**Το Omeka είναι η πηγή αλήθειας για το σχήμα**" to "**Το Omeka κάθε έργου είναι η πηγή αλήθειας για το σχήμα του έργου**". In the D17 row append " — επιλέγεται ανά έργο" after "/ S3" inside the bold text.

Directly after the D17 row add:

```markdown
| D18 | **Πολλά έργα σε ένα deployment** (2026-10-05). Κάθε έργο έχει δική του σύνδεση Omeka S, δικό του storage, δικό του σχήμα, δικές του εγγραφές και δικούς του καταχωρητές. Ο χρήστης δουλεύει σε ένα έργο τη φορά | Ένας οργανισμός με πολλές συλλογές. Σχεδιασμός: `docs/superpowers/specs/2026-10-05-multi-project-design.md` |
```

- [ ] **Step 2: Update `docs/data-model.md`**

(a) In the mermaid `erDiagram`, add relationships at the top:

```
    Projects ||--o{ ProjectMembers : "cascade"
    AspNetUsers ||--o{ ProjectMembers : "cascade"
    Projects ||--o{ ProjectSettings : "restrict"
    Projects ||--o{ Categories : "restrict"
    Projects ||--o{ Documents : "restrict"
```

and these entities:

```
    Projects {
        int Id PK
        nvarchar_200 Name
        nvarchar_100 Slug UK "αμετάβλητο - /p/{slug}"
        bit IsActive
        datetimeoffset CreatedAt
        nvarchar_200 CreatedBy "nullable"
    }

    ProjectMembers {
        int ProjectId PK
        nvarchar_450 UserId PK
    }

    ProjectSettings {
        int ProjectId PK
        nvarchar_100 Section PK
        nvarchar_100 Key PK
        nvarchar_max Value "κρυπτογραφημένο όταν IsSecret"
        bit IsSecret
    }
```

Add `int ProjectId FK "shadow"` as the second line of each of: Categories, SubCategories, DocumentTypes, Documents, DocumentFiles, FormTemplates, FieldDefinitions, Vocabularies, VocabularyTerms, PublishingMappings, SyncOutboxes, ReconciliationRuns. Add `int LastProjectId "nullable, χωρίς FK"` to AspNetUsers. Change the `PublishingMappings` `SourceKey UK` comment to `"μοναδικό ανά έργο"`. Remove the `Omeka`/`Storage` keys from the `InstanceSettings` note if any.

(b) In the «Ό,τι δεν φαίνεται σε ER» table add rows:

```markdown
| Έργα | `ProjectId` είναι shadow property (δεν υπάρχει στις κλάσεις — οι μισές οντότητες ζουν στο `DocPro.DynamicForms`). Μπαίνει με `IsProjectScoped()` στο configuration κάθε πίνακα |
| Φίλτρο έργου | Named query filter `"Project"` σε κάθε πίνακα έργου: `ProjectId == DocProDbContext.CurrentProjectId`. Χωρίς τρέχον έργο δεν φαίνεται τίποτα. Το soft delete είναι πλέον το named filter `"SoftDelete"` — `IgnoreQueryFilters()` χωρίς όρισμα απαγορεύεται |
| Σύνθετα FK | Κάθε αναφορά μεταξύ πινάκων έργου είναι `(XId, ProjectId) → (Id, ProjectId)`: η ίδια η βάση αρνείται εγγραφή με κατηγορία, τύπο, πρότυπο ή λεξιλόγιο άλλου έργου |
| Σφράγιση | Το `DocProDbContext.SaveChanges` γράφει το `ProjectId` σε κάθε νέα γραμμή έργου και αρνείται αποθήκευση χωρίς τρέχον έργο ή σε ξένο έργο |
```

and update the existing «Σύνθετα indexes» row to the project-aware indexes: `SyncOutboxes(ProjectId, State, NextAttemptAt)`, `ReconciliationRuns(ProjectId, StartedAt)`, `FieldDefinitions(ProjectId, Key)` non-unique, `PublishingMappings(ProjectId, SourceKey)` unique.

(c) In the «Διάταξη βασικών πεδίων» row change "μία γραμμή JSON στο `InstanceSettings`" to "μία γραμμή JSON στο `ProjectSettings` ανά έργο".

- [ ] **Step 3: Run the complete test suite**

Run each and record the summary line:

```bash
dotnet test --project tests/DocPro.DynamicForms.Tests/DocPro.DynamicForms.Tests.csproj
dotnet test --project tests/DocPro.Storage.Tests/DocPro.Storage.Tests.csproj
dotnet test --project tests/DocPro.Publishing.OmekaS.Tests/DocPro.Publishing.OmekaS.Tests.csproj
dotnet test --project tests/DocPro.Data.Tests/DocPro.Data.Tests.csproj
dotnet test --project tests/DocPro.Data.IntegrationTests/DocPro.Data.IntegrationTests.csproj
dotnet test --project tests/DocPro.Web.Tests/DocPro.Web.Tests.csproj
```

Expected: every run reports `Failed: 0`.

- [ ] **Step 4: Build as CI does**

Run: `dotnet build DocPro.Template.slnx -p:ContinuousIntegrationBuild=true`
Expected: Build succeeded with 0 warnings (CI turns warnings into errors).

- [ ] **Step 5: End-to-end check of the upgrade path**

With the `run-docpro-web` skill against a database that was created **before** this branch (restore a backup or check out `security-hardening`, run once to migrate, then come back): start the app, sign in as administrator and verify the existing records, fields, storage and Omeka settings all appear under `/p/default/…`, and that existing cataloguers land in Default.

- [ ] **Step 6: Commit**

```bash
git add PLAN.md docs/data-model.md
git commit -m "Document projects in the decision log and data model

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```
