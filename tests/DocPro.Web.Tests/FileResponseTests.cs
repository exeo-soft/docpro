using System.Net.Http.Headers;
using DocPro.Data.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DocPro.Web.Tests;

/// <summary>
/// <c>/files/{id}</c> serves bytes from this app's own origin, so whatever it labels as HTML or
/// SVG would run as this app, with the signed-in user's session. The label is not ours to trust:
/// the published-copy fallback passes on whatever Content-Type the Omeka server answered with.
/// </summary>
public sealed class FileResponseTests
{
    [Theory]
    [InlineData("image/png", "image/png")]
    [InlineData("image/jpeg", "image/jpeg")]
    [InlineData("application/pdf", "application/pdf")]
    [InlineData("IMAGE/PNG", "image/png")]
    [InlineData("application/pdf; name=scan.pdf", "application/pdf")]
    public async Task The_scan_types_are_served_as_themselves(string stored, string served)
    {
        var context = await ServeAsync(stored, "scan", GenuineBytes(served));

        Assert.Equal(served, context.Response.ContentType);
        Assert.StartsWith("inline", context.Response.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    [InlineData("application/xhtml+xml")]
    [InlineData("text/javascript")]
    [InlineData("")]
    [InlineData("not a media type")]
    public async Task Anything_else_is_a_download_the_browser_will_not_render(string stored)
    {
        var context = await ServeAsync(stored, "page");

        Assert.Equal("application/octet-stream", context.Response.ContentType);
        Assert.StartsWith("attachment", context.Response.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The label says PNG, the bytes say otherwise: renamed, corrupted, or swapped on the share. The
    /// browser is not asked to render something that is not what it claims.
    /// </summary>
    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    [InlineData("application/pdf")]
    public async Task A_scan_whose_bytes_contradict_its_type_is_only_a_download(string stored)
    {
        var context = await ServeAsync(stored, "scan", "<html><script>alert(1)</script>"u8.ToArray());

        Assert.Equal("application/octet-stream", context.Response.ContentType);
        Assert.StartsWith("attachment", context.Response.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Opened on its own in a tab, an image gets no script, no plugins and no origin.</summary>
    [Fact]
    public async Task An_image_is_sandboxed()
    {
        var context = await ServeAsync("image/png", "scan.png", GenuineBytes("image/png"));

        var policy = context.Response.Headers.ContentSecurityPolicy.ToString();
        Assert.Contains("sandbox", policy, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", policy, StringComparison.Ordinal);
    }

    /// <summary>
    /// The browser's PDF viewer will not draw inside a sandbox, so a PDF only gets a policy that
    /// pins where it may be framed — and, being set here, stops the page policy replacing it.
    /// </summary>
    [Fact]
    public async Task A_pdf_can_only_be_framed_by_this_app()
    {
        var context = await ServeAsync("application/pdf", "scan.pdf", GenuineBytes("application/pdf"));

        var policy = context.Response.Headers.ContentSecurityPolicy.ToString();
        Assert.Contains("frame-ancestors 'self'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("sandbox", policy, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_file_name_survives_in_greek()
    {
        var context = await ServeAsync("application/pdf", "Φάκελος 12.pdf", GenuineBytes("application/pdf"));

        var disposition = ContentDispositionHeaderValue.Parse(context.Response.Headers.ContentDisposition.ToString());
        Assert.Equal("Φάκελος 12.pdf", disposition.FileNameStar);
    }

    [Fact]
    public async Task The_bytes_are_sent_unchanged()
    {
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

        var context = await ServeAsync("image/jpeg", "scan.jpg", bytes);

        Assert.Equal(bytes, ((MemoryStream)context.Response.Body).ToArray());
    }

    private static byte[] GenuineBytes(string mimeType) => mimeType switch
    {
        "image/png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0],
        "image/jpeg" => [0xFF, 0xD8, 0xFF, 0xE0, 0],
        _ => "%PDF-1.7 "u8.ToArray(),
    };

    private static async Task<HttpContext> ServeAsync(string contentType, string fileName, byte[]? bytes = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();

        var content = new DocumentFileContent(new MemoryStream(bytes ?? [0]), contentType, FromPublishingTarget: false);
        var result = await FileEndpoints.ServeAsync(context.Response, content, fileName, TestContext.Current.CancellationToken);
        await result.ExecuteAsync(context);

        return context;
    }
}
