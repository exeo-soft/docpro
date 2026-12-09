using System.Globalization;
using System.Text;
using System.Text.Json;
using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

/// <summary>The three ingest adapters of PLAN.md §7.2, each against a fake Omeka.</summary>
public class OmekaSPublishingTargetIngestMediaTests
{
    private const string KeyIdentity = "test-identity";
    private const string KeyCredential = "test-credential";

    private static OmekaConnectionSettings ConnectionFor(WireMockServer server) =>
        new(server.Url!, KeyIdentity, KeyCredential);

    private static IRequestBuilder AuthenticatedRequest(string path) =>
        Request.Create()
            .WithPath(path)
            .WithParam("key_identity", KeyIdentity)
            .WithParam("key_credential", KeyCredential);

    private static OmekaSPublishingTarget TargetFor(WireMockServer server, HttpClient httpClient) =>
        new(new OmekaApiClient(httpClient), ConnectionFor(server));

    private static void StubMediaCreate(WireMockServer server, int mediaId) =>
        server
            .Given(AuthenticatedRequest("/api/media").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(string.Create(CultureInfo.InvariantCulture, $"{{\"o:id\":{mediaId}}}")));

    private static IReadOnlyList<string> MediaRequestBodies(WireMockServer server) =>
        [.. server.LogEntries
            .Where(entry => string.Equals(entry.RequestMessage?.Method, "POST", StringComparison.Ordinal))
            .Select(entry => entry.RequestMessage?.Body ?? string.Empty)];

    private static DocumentMediaSnapshot MultipartFile(string correlationKey, string fileName, string content) =>
        new(correlationKey, fileName, "application/pdf", MediaIngestMode.Multipart)
        {
            SizeBytes = content.Length,
            OpenReadAsync = _ => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(content))),
        };

    [Fact]
    public async Task IngestMediaAsync_Multipart_SendsTheFileAndReturnsTheMediaId()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 55);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.IngestMediaAsync(
            "42", [MultipartFile("DocumentFile:1", "σελίδα-1.pdf", "PDF-BYTES")], TestContext.Current.CancellationToken);

        Assert.Null(result.FatalError);
        var item = Assert.Single(result.Results);
        Assert.True(item.Success);
        Assert.Equal("DocumentFile:1", item.CorrelationKey);
        Assert.Equal("55", item.ExternalMediaId);

        var body = Assert.Single(MediaRequestBodies(server));
        Assert.Contains("name=\"data\"", body, StringComparison.Ordinal);
        Assert.Contains("name=\"file[0]\"", body, StringComparison.Ordinal);
        Assert.Contains("PDF-BYTES", body, StringComparison.Ordinal);
        Assert.Contains("\"o:ingester\":\"upload\"", body, StringComparison.Ordinal);
        Assert.Contains("\"file_index\":\"0\"", body, StringComparison.Ordinal);
    }

    /// <summary>The item id goes back as the JSON number Omeka gave us, never as a string.</summary>
    [Fact]
    public async Task IngestMediaAsync_Sideload_SendsIngestFilenameAndNumericItemId()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 56);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var media = new DocumentMediaSnapshot("DocumentFile:2", "σελίδα-2.pdf", "application/pdf", MediaIngestMode.Sideload)
        {
            SideloadFileName = "2026/09/σελίδα-2.pdf",
        };

        var result = await target.IngestMediaAsync("42", [media], TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(result.Results).Success);

        var body = JsonDocument.Parse(Assert.Single(MediaRequestBodies(server))).RootElement;
        Assert.Equal("sideload", body.GetProperty("o:ingester").GetString());
        Assert.Equal("2026/09/σελίδα-2.pdf", body.GetProperty("ingest_filename").GetString());
        Assert.Equal("σελίδα-2.pdf", body.GetProperty("o:source").GetString());
        Assert.Equal(JsonValueKind.Number, body.GetProperty("o:item").GetProperty("o:id").ValueKind);
        Assert.Equal(42, body.GetProperty("o:item").GetProperty("o:id").GetInt32());
    }

    /// <summary>
    /// PLAN.md §7.2: <c>o:source</c> has to accompany <c>ingest_url</c>, or Omeka records the URL
    /// itself as the source and our SAS token ends up sitting in its database.
    /// </summary>
    [Fact]
    public async Task IngestMediaAsync_SignedUrl_SendsCleanSourceAlongsideTheUrl()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 57);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        const string signedUrl = "https://example.blob.core.windows.net/docs/2026/09/p3.pdf?sig=SECRET";
        var media = new DocumentMediaSnapshot("DocumentFile:3", "σελίδα-3.pdf", "application/pdf", MediaIngestMode.SignedUrl)
        {
            GetSignedUrlAsync = _ => Task.FromResult(signedUrl),
        };

        var result = await target.IngestMediaAsync("42", [media], TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(result.Results).Success);

        var body = JsonDocument.Parse(Assert.Single(MediaRequestBodies(server))).RootElement;
        Assert.Equal("url", body.GetProperty("o:ingester").GetString());
        Assert.Equal(signedUrl, body.GetProperty("ingest_url").GetString());
        Assert.Equal("σελίδα-3.pdf", body.GetProperty("o:source").GetString());
    }

    /// <summary>The token is minted when the file's turn comes, not when the batch is built (PLAN.md §7.2).</summary>
    [Fact]
    public async Task IngestMediaAsync_SignedUrl_RequestsOneUrlPerFileAtIngestTime()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 58);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var minted = 0;
        DocumentMediaSnapshot SignedFile(string correlationKey) =>
            new(correlationKey, "σελίδα.pdf", "application/pdf", MediaIngestMode.SignedUrl)
            {
                GetSignedUrlAsync = _ =>
                {
                    minted++;
                    return Task.FromResult(string.Create(CultureInfo.InvariantCulture, $"https://example.blob.core.windows.net/docs/p.pdf?sig=SECRET{minted}"));
                },
            };

        var result = await target.IngestMediaAsync(
            "42", [SignedFile("DocumentFile:1"), SignedFile("DocumentFile:2")], TestContext.Current.CancellationToken);

        Assert.All(result.Results, item => Assert.True(item.Success));
        Assert.Equal(2, minted);
    }

    [Fact]
    public async Task IngestMediaAsync_RejectedFile_FailsAloneAndTheBatchCarriesOn()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/media").UsingPost().WithBody(body => body!.Contains("bad.pdf", StringComparison.Ordinal)))
            .RespondWith(Response.Create().WithStatusCode(500));
        StubMediaCreate(server, 59);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.IngestMediaAsync(
            "42",
            [MultipartFile("DocumentFile:1", "bad.pdf", "BROKEN"), MultipartFile("DocumentFile:2", "good.pdf", "FINE")],
            TestContext.Current.CancellationToken);

        Assert.Null(result.FatalError);
        Assert.Equal(2, result.Results.Count);

        var failed = result.Results.Single(r => string.Equals(r.CorrelationKey, "DocumentFile:1", StringComparison.Ordinal));
        Assert.False(failed.Success);
        Assert.Null(failed.ExternalMediaId);
        Assert.Contains("500", failed.ErrorMessage ?? string.Empty, StringComparison.Ordinal);

        var succeeded = result.Results.Single(r => string.Equals(r.CorrelationKey, "DocumentFile:2", StringComparison.Ordinal));
        Assert.True(succeeded.Success);
        Assert.Equal("59", succeeded.ExternalMediaId);
    }

    [Fact]
    public async Task IngestMediaAsync_MissingModeSpecificInput_FailsThatFileWithoutCallingOmeka()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 60);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var media = new DocumentMediaSnapshot("DocumentFile:9", "σελίδα.pdf", "application/pdf", MediaIngestMode.Sideload);

        var result = await target.IngestMediaAsync("42", [media], TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(result.Results).Success);
        Assert.Empty(server.LogEntries);
    }

    [Fact]
    public async Task IngestMediaAsync_NonNumericItemId_IsFatalForTheWholeBatch()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 61);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.IngestMediaAsync(
            "not-an-id", [MultipartFile("DocumentFile:1", "σελίδα.pdf", "BYTES")], TestContext.Current.CancellationToken);

        Assert.NotNull(result.FatalError);
        Assert.Empty(result.Results);
        Assert.Empty(server.LogEntries);
    }

    [Fact]
    public async Task IngestMediaAsync_UnreachableTarget_KeepsTheFilesItAlreadySent()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 62);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        // The second file reads its bytes from a stream that throws — the same shape as storage
        // dropping mid-batch, and the reason Results has to survive a fatal error.
        var failing = new DocumentMediaSnapshot("DocumentFile:2", "σελίδα.pdf", "application/pdf", MediaIngestMode.Multipart)
        {
            OpenReadAsync = _ => Task.FromException<Stream>(new IOException("η αποθήκευση δεν απαντά")),
        };

        var result = await target.IngestMediaAsync(
            "42", [MultipartFile("DocumentFile:1", "σελίδα-1.pdf", "BYTES"), failing], TestContext.Current.CancellationToken);

        Assert.NotNull(result.FatalError);
        var kept = Assert.Single(result.Results);
        Assert.True(kept.Success);
        Assert.Equal("DocumentFile:1", kept.CorrelationKey);
    }

    /// <summary>
    /// A file that is not what it claims to be stays that way however often it is retried, so it
    /// fails on its own — it must not stop the pages after it, as a batch-wide error would.
    /// </summary>
    [Fact]
    public async Task IngestMediaAsync_Multipart_AFileThatFailsItsCheckFailsAloneAndTheRestGoAhead()
    {
        using var server = WireMockServer.Start();
        StubMediaCreate(server, 57);

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);
        var impostor = new DocumentMediaSnapshot("DocumentFile:1", "renamed.pdf", "application/pdf", MediaIngestMode.Multipart)
        {
            OpenReadAsync = _ => throw new InvalidDataException("Το αρχείο 'renamed.pdf' δεν είναι PDF."),
        };

        var result = await target.IngestMediaAsync(
            "42", [impostor, MultipartFile("DocumentFile:2", "page2.pdf", "%PDF-1.7")], TestContext.Current.CancellationToken);

        Assert.Null(result.FatalError);
        Assert.Collection(result.Results,
            failed =>
            {
                Assert.False(failed.Success);
                Assert.Equal("DocumentFile:1", failed.CorrelationKey);
                Assert.Contains("renamed.pdf", failed.ErrorMessage, StringComparison.Ordinal);
            },
            sent => Assert.True(sent.Success));
        Assert.Single(MediaRequestBodies(server));
    }
}
