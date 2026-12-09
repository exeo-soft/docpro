using System.Net.Http.Headers;
using DocPro.Core;
using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Storage;

namespace DocPro.Web;

/// <summary>
/// <c>/files/{id}</c>: the bytes of one scan, streamed by the app itself.
/// </summary>
/// <remarks>
/// FileSystem/Ftps/Sftp have no signed URLs (StorageCapabilities.CanSignUrl), so the app streams
/// bytes itself (PLAN.md §7.3). The storage source is read first; the published copy is only the
/// fallback for when it is unreachable (IDocumentFileContentReader). The URL carries no project, so
/// <see cref="ProjectFileAccess.FindServableAsync"/> looks the file up across every project and
/// checks access to the one it belongs to before anything is read (spec §5.3).
/// </remarks>
internal static class FileEndpoints
{
    /// <summary>
    /// What the viewer shows, and so all this endpoint will label as such. Everything else is sent
    /// as an opaque download: these bytes come from this app's origin, and an HTML or SVG file the
    /// browser rendered here would run as the app, with the user's session. The stored type is not
    /// ours to trust — the published-copy fallback passes on whatever the Omeka server said.
    /// </summary>
    private static readonly HashSet<string> RenderableTypes =
        new(["image/png", "image/jpeg", "application/pdf"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// For an image opened on its own: no script, no plugins, no origin. Inline styles are what the
    /// browser's own image page uses to centre the picture.
    /// </summary>
    private const string ImagePolicy = "sandbox; default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'self'";

    /// <summary>
    /// The browser's PDF viewer refuses to draw inside a sandbox, so a PDF only gets told who may
    /// frame it. Setting it at all also keeps the page policy from replacing it.
    /// </summary>
    private const string PdfPolicy = "frame-ancestors 'self'";

    public static IEndpointRouteBuilder MapDocProFileEndpoints(this IEndpointRouteBuilder endpoints)
    {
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

        return endpoints;
    }

    internal static async Task<IResult> ServeAsync(HttpResponse response, DocumentFileContent content, string fileName, CancellationToken cancellationToken)
    {
        var declared = MediaTypeHeaderValue.TryParse(content.ContentType, out var parsed)
            && parsed.MediaType is { } mediaType
            && RenderableTypes.Contains(mediaType)
                ? parsed.MediaType.ToLowerInvariant()
                : null;

        // The label is only believed when the first bytes agree with it (ScanFileFormats): a renamed
        // or swapped file goes out as an opaque download, never as something for the browser to draw.
        var renderable = declared is not null
            && await ScanFileFormats.StreamMatchesAsync(content.Content, declared, cancellationToken);
        var contentType = renderable ? declared! : "application/octet-stream";

        // FileNameStar alone: RFC 5987 encoding carries Greek names intact, and every browser this
        // app supports reads it.
        response.Headers.ContentDisposition = new ContentDispositionHeaderValue(renderable ? "inline" : "attachment")
        {
            FileNameStar = fileName,
        }.ToString();

        response.Headers.ContentSecurityPolicy = contentType switch
        {
            "application/pdf" => PdfPolicy,
            "application/octet-stream" => "sandbox; default-src 'none'",
            _ => ImagePolicy,
        };

        return Results.Stream(content.Content, contentType);
    }
}
