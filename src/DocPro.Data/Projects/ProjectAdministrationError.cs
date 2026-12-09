namespace DocPro.Data.Projects;

/// <summary>Codes rather than messages: the Projects page turns each into localised text.</summary>
public enum ProjectAdministrationError
{
    None,
    NameRequired,
    SlugInvalid,
    SlugTaken,
    NotFound,

    /// <summary>A concurrent change made <see cref="IProjectAdministrationService.DeleteAsync"/>'s
    /// transaction fail. Nothing was deleted — the whole transaction rolled back.</summary>
    DeleteFailed,
}
