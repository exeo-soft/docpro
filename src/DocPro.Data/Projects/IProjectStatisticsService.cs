namespace DocPro.Data.Projects;

public interface IProjectStatisticsService
{
    /// <summary>Counts for each of <paramref name="projectIds"/>; every id is present, with zeros when it has nothing.</summary>
    Task<IReadOnlyDictionary<int, ProjectStatistics>> GetAsync(IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default);
}
