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
