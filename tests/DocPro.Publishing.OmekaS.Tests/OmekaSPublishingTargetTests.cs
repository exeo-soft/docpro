using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

public class OmekaSPublishingTargetTests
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

    [Fact]
    public async Task TestConnectionAsync_UnreachableHost_ReturnsNotReachable()
    {
        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        // Nothing is listening on this port — a real network failure, not a stubbed response.
        var connection = new OmekaConnectionSettings("http://127.0.0.1:1", KeyIdentity, KeyCredential);
        var target = new OmekaSPublishingTarget(apiClient, connection);

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.False(result.IsReachable);
        Assert.False(result.IsAuthenticated);
        Assert.False(result.CanWrite);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task TestConnectionAsync_NotOmekaAtThisUrl_ReturnsNotReachableAndShortCircuits()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(404));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.False(result.IsReachable);
        Assert.False(result.IsAuthenticated);
        Assert.False(result.CanWrite);
        Assert.Single(server.LogEntries); // only the reachability check ran — no point checking credentials against a non-Omeka URL
    }

    [Fact]
    public async Task TestConnectionAsync_ReachableButBadCredentials_ReturnsNotAuthenticated()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/users").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(401));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsReachable);
        Assert.False(result.IsAuthenticated);
        Assert.False(result.CanWrite);
    }

    [Fact]
    public async Task TestConnectionAsync_AuthenticatedButForbiddenWrite_ReturnsCannotWrite()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/users").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(403));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsReachable);
        Assert.True(result.IsAuthenticated);
        Assert.False(result.CanWrite);
    }

    /// <summary>
    /// Omeka's <c>ApiController::create()</c> sets no status code, and <c>ApiJsonStrategy</c> answers
    /// 200 whenever the response carries content — so a successful create is 200, never 201. The
    /// suite used to stub 201 everywhere, which is why demanding 201 in production went unnoticed:
    /// every write was reported as a permission failure against a key that could write perfectly well.
    /// </summary>
    [Fact]
    public async Task TestConnectionAsync_CreateAnsweredWith201_IsStillTreatedAsSuccess()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/users").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(201).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsFullyConnected);
    }

    /// <summary>
    /// The cleanup in the <c>finally</c> block is the only thing keeping probe items off a live
    /// catalogue, so it has to survive a status we did not predict. It previously did not: the id was
    /// read after the status check, so an unexpected status returned early and orphaned the item.
    /// </summary>
    [Fact]
    public async Task TestConnectionAsync_UnexpectedStatusButItemWasCreated_StillDeletesIt()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/users").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(500).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.False(result.CanWrite);
        Assert.Contains(server.LogEntries, entry =>
            string.Equals(entry.RequestMessage?.Path, "/api/items/42", StringComparison.Ordinal) &&
            string.Equals(entry.RequestMessage?.Method, "DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TestConnectionAsync_FullSuccess_ReturnsFullyConnectedAndCleansUpProbeItem()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/users").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var result = await target.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsFullyConnected);
        Assert.Null(result.ErrorMessage);
        Assert.Contains(server.LogEntries, entry =>
            string.Equals(entry.RequestMessage?.Path, "/api/items/42", StringComparison.Ordinal) &&
            string.Equals(entry.RequestMessage?.Method, "DELETE", StringComparison.Ordinal));
    }
}
