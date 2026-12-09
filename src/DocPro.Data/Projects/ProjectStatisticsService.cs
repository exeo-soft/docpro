using DocPro.Data.Cataloguing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Projects;

/// <summary>
/// Per-project counts for the project picker: total, drafts, and failed syncs in one query.
/// </summary>
public sealed class ProjectStatisticsService(IDbContextFactory<DocProDbContext> dbFactory) : IProjectStatisticsService
{
    public async Task<IReadOnlyDictionary<int, ProjectStatistics>> GetAsync(IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var rows = await db.Documents
            .IgnoreQueryFilters([ProjectScoping.FilterName])
            .Where(d => projectIds.Contains(EF.Property<int>(d, ProjectScoping.PropertyName)))
            .GroupBy(d => new
            {
                ProjectId = EF.Property<int>(d, ProjectScoping.PropertyName),
                d.Status,
                SyncState = d.Sync.State,
            })
            .Select(g => new
            {
                g.Key.ProjectId,
                g.Key.Status,
                g.Key.SyncState,
                Count = g.Count(),
            })
            .ToListAsync(cancellationToken);

        var stats = rows
            .GroupBy(r => r.ProjectId)
            .ToDictionary(
                g => g.Key,
                g => new ProjectStatistics(
                    g.Sum(x => x.Count),
                    g.Where(x => x.Status == DocumentStatus.Draft).Sum(x => x.Count),
                    g.Where(x => x.SyncState == SyncState.Failed).Sum(x => x.Count)));

        return projectIds.Distinct().ToDictionary(
            id => id,
            id => stats.TryGetValue(id, out var s) ? s : new ProjectStatistics(0, 0, 0));
    }
}
