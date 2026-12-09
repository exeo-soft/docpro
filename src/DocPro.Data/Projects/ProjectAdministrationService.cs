using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DocPro.Data.Projects;

public sealed class ProjectAdministrationService(IDbContextFactory<DocProDbContext> dbFactory, TimeProvider timeProvider) : IProjectAdministrationService
{
    public async Task<IReadOnlyList<ProjectOverview>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);

        var members = await db.ProjectMembers
            .GroupBy(m => m.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Count, cancellationToken);

        var documents = await db.Documents
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .GroupBy(d => EF.Property<int>(d, ProjectScoping.PropertyName))
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Count, cancellationToken);

        var settings = await db.ProjectSettings
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(s => !s.IsSecret
                && ((s.Section == "Storage" && s.Key == "Provider")
                || (s.Section == "Omeka" && (s.Key == "Enabled" || s.Key == "SchemaImportedAt"))))
            .Select(s => new { ProjectId = EF.Property<int>(s, ProjectScoping.PropertyName), s.Section, s.Key, s.Value })
            .ToListAsync(cancellationToken);

        bool Has(int projectId, string section, string key, Func<string, bool> test) =>
            settings.Any(s => s.ProjectId == projectId
                && string.Equals(s.Section, section, StringComparison.Ordinal)
                && string.Equals(s.Key, key, StringComparison.Ordinal)
                && test(s.Value));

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
                SchemaImported: Has(p.Id, "Omeka", "SchemaImportedAt", v => !string.IsNullOrWhiteSpace(v)),
                NameEn: p.NameEn)),
        ];
    }

    public async Task<ProjectAdministrationResult> CreateAsync(string name, string? nameEn, string slug, string? createdBy, CancellationToken cancellationToken = default)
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
            NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
            Slug = slug,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = createdBy,
        };
        db.Projects.Add(project);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (await SlugTakenAsync(slug, cancellationToken))
            {
                return ProjectAdministrationResult.Failure(ProjectAdministrationError.SlugTaken);
            }

            throw;
        }

        return ProjectAdministrationResult.Success(project.Id);
    }

    public async Task<ProjectAdministrationResult> RenameAsync(int projectId, string name, string? nameEn, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.NameRequired);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var updated = await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(p => p.Name, name.Trim())
                      .SetProperty(p => p.NameEn, string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim()),
                cancellationToken);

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

    public async Task<ProjectAdministrationResult> DeleteAsync(int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        Task<int> DeleteScoped<TEntity>(DbSet<TEntity> set, params string[] filters) where TEntity : class =>
            set.IgnoreQueryFilters(filters)
                .Where(e => EF.Property<int>(e, ProjectScoping.PropertyName) == projectId)
                .ExecuteDeleteAsync(cancellationToken);

        try
        {
            await DeleteScoped(db.DocumentFiles, ProjectScoping.FilterName);
            await DeleteScoped(db.Documents, ProjectScoping.FilterName, ProjectScoping.SoftDeleteFilterName);
            await DeleteScoped(db.ReconciliationRuns, ProjectScoping.FilterName);
            await DeleteScoped(db.PublishingMappings, ProjectScoping.FilterName);
            await DeleteScoped(db.FieldDefinitions, ProjectScoping.FilterName);
            await DeleteScoped(db.FormTemplates, ProjectScoping.FilterName);
            await DeleteScoped(db.VocabularyTerms, ProjectScoping.FilterName);
            await DeleteScoped(db.Vocabularies, ProjectScoping.FilterName);
            await DeleteScoped(db.SubCategories, ProjectScoping.FilterName);
            await DeleteScoped(db.Categories, ProjectScoping.FilterName);
            await DeleteScoped(db.DocumentTypes, ProjectScoping.FilterName);
            await DeleteScoped(db.ProjectSettings, ProjectScoping.FilterName);

            await db.ProjectMembers.Where(m => m.ProjectId == projectId).ExecuteDeleteAsync(cancellationToken);
            await db.Users.Where(u => u.LastProjectId == projectId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastProjectId, (int?)null), cancellationToken);

            var deleted = await db.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync(cancellationToken);
            if (deleted == 0)
            {
                return ProjectAdministrationResult.Failure(ProjectAdministrationError.NotFound);
            }

            await tx.CommitAsync(cancellationToken);
            return ProjectAdministrationResult.Success(projectId);
        }
        catch (Exception ex) when (ex is DbUpdateException or PostgresException)
        {
            return ProjectAdministrationResult.Failure(ProjectAdministrationError.DeleteFailed);
        }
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
