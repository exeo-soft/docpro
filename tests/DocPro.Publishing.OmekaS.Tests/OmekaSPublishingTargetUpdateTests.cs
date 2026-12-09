using System.Globalization;
using System.Text.Json;
using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

public class OmekaSPublishingTargetUpdateTests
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

    private static void StubTitlePropertyLookup(WireMockServer server, int propertyId) =>
        server
            .Given(AuthenticatedRequest("/api/properties").UsingGet().WithParam("term", "dcterms:title"))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(string.Create(CultureInfo.InvariantCulture, $"[{{\"o:id\":{propertyId}}}]")));

    private static OmekaSPublishingTarget TargetFor(WireMockServer server, HttpClient httpClient) =>
        new(new OmekaApiClient(httpClient), ConnectionFor(server));

    private static string? LastPutBody(WireMockServer server) =>
        server.LogEntries
            .Where(entry => string.Equals(entry.RequestMessage?.Method, "PUT", StringComparison.Ordinal))
            .Select(entry => entry.RequestMessage?.Body)
            .LastOrDefault();

    [Fact]
    public async Task UpdateAsync_Success_ReturnsExternalIdFromResponse()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42,\"o:media\":[]}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingPut())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.UpdateAsync("42", new DocumentPublishingSnapshot("Νέος τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal("42", result.ExternalItemId);
        Assert.Null(result.ErrorMessage);
    }

    /// <summary>PLAN.md §11 pitfall 7 — a PUT replaces the whole representation, so media the payload omits is dropped.</summary>
    [Fact]
    public async Task UpdateAsync_ItemHasMedia_CarriesItIntoThePutPayload()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42,\"o:media\":[{\"o:id\":101},{\"o:id\":102}]}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingPut())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.UpdateAsync("42", new DocumentPublishingSnapshot("Τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.True(result.Success);

        var body = LastPutBody(server);
        Assert.NotNull(body);
        var media = JsonDocument.Parse(body).RootElement.GetProperty("o:media");
        Assert.Equal([101, 102], media.EnumerateArray().Select(m => m.GetProperty("o:id").GetInt32()));
    }

    /// <summary>A PUT without o:media would drop the item's files; a failed update is retried, lost files are not.</summary>
    [Fact]
    public async Task UpdateAsync_ItemNotReadable_FailsWithoutSendingThePut()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(500));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingPut())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.UpdateAsync("42", new DocumentPublishingSnapshot("Τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        Assert.Null(LastPutBody(server));
    }

    [Fact]
    public async Task UpdateAsync_PutRejected_ReturnsFailure()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingPut())
            .RespondWith(Response.Create().WithStatusCode(403));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.UpdateAsync("42", new DocumentPublishingSnapshot("Τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.ExternalItemId);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ItemExistsAsync_Found_ReportsExists()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ItemExistsAsync("42", TestContext.Current.CancellationToken);

        Assert.Equal(ItemExistence.Exists, result.Existence);
    }

    [Fact]
    public async Task ItemExistsAsync_NotFound_ReportsMissing()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(404));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ItemExistsAsync("42", TestContext.Current.CancellationToken);

        Assert.Equal(ItemExistence.Missing, result.Existence);
    }

    /// <summary>
    /// The load-bearing case: an outage or a rotated key must never read as a deletion, or
    /// reconciliation would report the whole catalogue as gone over one bad afternoon.
    /// </summary>
    [Theory]
    [InlineData(401)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task ItemExistsAsync_UnexpectedStatus_ReportsUnknownRatherThanMissing(int statusCode)
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(statusCode));

        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ItemExistsAsync("42", TestContext.Current.CancellationToken);

        Assert.Equal(ItemExistence.Unknown, result.Existence);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ItemExistsAsync_Unreachable_ReportsUnknown()
    {
        using var server = WireMockServer.Start();
        var connection = ConnectionFor(server);
        server.Stop();

        using var httpClient = new HttpClient();
        var target = new OmekaSPublishingTarget(new OmekaApiClient(httpClient), connection);

        var result = await target.ItemExistsAsync("42", TestContext.Current.CancellationToken);

        Assert.Equal(ItemExistence.Unknown, result.Existence);
    }
}
