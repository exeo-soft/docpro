namespace DocPro.Data.Projects;

/// <summary>The Administrator's project management (spec §6.1/§6.2). Membership is one table, editable from either side.</summary>
public interface IProjectAdministrationService
{
    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<ProjectOverview>> ListAsync(CancellationToken cancellationToken = default);

    Task<ProjectAdministrationResult> CreateAsync(string name, string? nameEn, string slug, string? createdBy, CancellationToken cancellationToken = default);

    /// <summary>The name only — slugs never change (spec §6.1).</summary>
    Task<ProjectAdministrationResult> RenameAsync(int projectId, string name, string? nameEn, CancellationToken cancellationToken = default);

    Task<ProjectAdministrationResult> SetActiveAsync(int projectId, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes the project and every row scoped to it (spec §6.1). <c>NotFound</c> when
    /// the project does not exist, otherwise <c>Success</c>.
    /// </summary>
    Task<ProjectAdministrationResult> DeleteAsync(int projectId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetMemberIdsAsync(int projectId, CancellationToken cancellationToken = default);

    Task SetMembersAsync(int projectId, IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<int>> GetProjectIdsOfUserAsync(string userId, CancellationToken cancellationToken = default);

    Task SetProjectsOfUserAsync(string userId, IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default);

    /// <summary>Project ids per user id, for the Users page — one query instead of one per row.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<int>>> GetMembershipsByUserAsync(CancellationToken cancellationToken = default);
}
