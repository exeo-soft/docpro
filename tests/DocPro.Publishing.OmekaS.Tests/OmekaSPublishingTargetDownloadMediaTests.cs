using System.Text;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

/// <summary>
/// Reading an uploaded file back — the viewer's fallback when the storage source is unreachable.
/// Everything here is "null, never throw": a failed fallback is a placeholder, not a 500.
/// </summary>
public class OmekaSPublishingTargetDownloadMediaTests
{
    private const string KeyIdentity = "test-identity";
    private const string KeyCredential = "test-credential";

    private static readonly byte[] OriginalBytes = [0xFF, 0xD8, 0x01];
    private static readonly byte[] LargeBytes = [0xFF, 0xD8, 0x02];

    private static OmekaSPublishingTarget TargetFor(WireMockServer server, HttpClient httpClient) =>
        new(new OmekaApiClient(httpClient), new OmekaConnectionSettings(server.Url!, KeyIdentity, KeyCredential));

    private static void GivenMedia(WireMockServer server, string body) =>
        server.Given(Request.Create().WithPath("/api/media/42").UsingGet()
                .WithParam("key_identity", KeyIdentity)
                .WithParam("key_credential", KeyCredential))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(body, encoding: Encoding.UTF8));

    private static void GivenFile(WireMockServer server, string path, byte[] content) =>
        server.Given(Request.Create().WithPath(path).UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "image/jpeg").WithBody(content));

    private static string MediaJson(WireMockServer server) =>
        $$$"""{"o:id":42,"o:media_type":"image/jpeg","o:original_url":"{{{server.Url}}}/files/original/a.jpg","o:thumbnail_urls":{"large":"{{{server.Url}}}/files/large/a.jpg"}}""";

    [Fact]
    public async Task DownloadMediaAsync_Original_ReturnsOriginalBytes()
    {
        using var server = WireMockServer.Start();
        using var httpClient = new HttpClient();
        GivenMedia(server, MediaJson(server));
        GivenFile(server, "/files/original/a.jpg", OriginalBytes);
        GivenFile(server, "/files/large/a.jpg", LargeBytes);

        var result = await TargetFor(server, httpClient).DownloadMediaAsync("42", TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(OriginalBytes, result.Content);
        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public async Task DownloadMediaAsync_DoesNotSendApiKeyToFileUrl()
    {
        using var server = WireMockServer.Start();
        using var httpClient = new HttpClient();
        GivenMedia(server, MediaJson(server));
        GivenFile(server, "/files/original/a.jpg", OriginalBytes);

        await TargetFor(server, httpClient).DownloadMediaAsync("42", TestContext.Current.CancellationToken);

        var fileRequest = Assert.Single(server.LogEntries, e => string.Equals(e.RequestMessage!.Path, "/files/original/a.jpg", StringComparison.Ordinal));
        Assert.DoesNotContain("key_", fileRequest.RequestMessage!.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadMediaAsync_MediaNotFound_ReturnsNull()
    {
        using var server = WireMockServer.Start();
        using var httpClient = new HttpClient();
        server.Given(Request.Create().WithPath("/api/media/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(404));

        var result = await TargetFor(server, httpClient).DownloadMediaAsync("42", TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task DownloadMediaAsync_FileMissing_ReturnsNull()
    {
        using var server = WireMockServer.Start();
        using var httpClient = new HttpClient();
        GivenMedia(server, MediaJson(server));
        server.Given(Request.Create().WithPath("/files/original/a.jpg").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(404));

        var result = await TargetFor(server, httpClient).DownloadMediaAsync("42", TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task DownloadMediaAsync_NonNumericId_ReturnsNullWithoutCalling()
    {
        using var server = WireMockServer.Start();
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).DownloadMediaAsync("not-an-id", TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Empty(server.LogEntries);
    }
}
