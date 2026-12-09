using System.Globalization;

using DocPro.Publishing;
using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

public class OmekaSPublishingTargetPublishTests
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

    private static void StubTitlePropertyLookup(WireMockServer server, int propertyId)
    {
        server
            .Given(AuthenticatedRequest("/api/properties").UsingGet().WithParam("term", "dcterms:title"))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(string.Create(CultureInfo.InvariantCulture, $"[{{\"o:id\":{propertyId}}}]")));
    }

    [Fact]
    public async Task PublishAsync_FullSuccess_ReturnsExternalIdAndNeverDeletes()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], []);

        var result = await target.PublishAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal("42", result.ExternalItemId);
        Assert.Null(result.ErrorMessage);
        Assert.DoesNotContain(server.LogEntries, entry => string.Equals(entry.RequestMessage?.Method, "DELETE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishAsync_SendsIsPublicFromSettings(bool publishAsPublic)
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server) with { PublishAsPublic = publishAsPublic });

        var result = await target.PublishAsync(new DocumentPublishingSnapshot("Τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        var post = Assert.Single(server.LogEntries, entry => string.Equals(entry.RequestMessage?.Method, "POST", StringComparison.Ordinal));
        Assert.Contains(publishAsPublic ? "\"o:is_public\":true" : "\"o:is_public\":false", post.RequestMessage!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_ForbiddenCreate_ReturnsFailureWithoutExternalId()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(403));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], []);

        var result = await target.PublishAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.ExternalItemId);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task PublishAsync_TitlePropertyNotFound_ReturnsFailureWithWarning()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/properties").UsingGet().WithParam("term", "dcterms:title"))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], []);

        var result = await target.PublishAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.ExternalItemId);
        Assert.Single(result.Warnings);
        Assert.DoesNotContain(server.LogEntries, entry => string.Equals(entry.RequestMessage?.Path, "/api/items", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnpublishAsync_SuccessfulDelete_ReturnsSuccess()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.UnpublishAsync("42", TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task UnpublishAsync_AlreadyGone_TreatsNotFoundAsSuccess()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(404));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.UnpublishAsync("42", TestContext.Current.CancellationToken);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task UnpublishAsync_ServerError_ReturnsFailure()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(500));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.UnpublishAsync("42", TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }
}
