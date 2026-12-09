namespace DocPro.Data.Projects;

public sealed record ProjectAdministrationResult(ProjectAdministrationError Error, int? ProjectId = null)
{
    public bool Succeeded => Error == ProjectAdministrationError.None;

    public static ProjectAdministrationResult Success(int? projectId = null) => new(ProjectAdministrationError.None, projectId);

    public static ProjectAdministrationResult Failure(ProjectAdministrationError error) => new(error);
}
