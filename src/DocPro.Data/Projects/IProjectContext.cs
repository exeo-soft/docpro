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
