using System.Globalization;
using System.Text.Json;
using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

public class OmekaSPublishingTargetListPropertiesTests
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

    private static IRequestBuilder PropertiesPage(int page) =>
        AuthenticatedRequest("/api/properties").UsingGet().WithParam("page", page.ToString(CultureInfo.InvariantCulture)).WithParam("per_page", "100");

    [Fact]
    public async Task ListPropertiesAsync_TermFieldPresent_UsesItDirectly()
    {
        using var server = WireMockServer.Start();
        server
            .Given(PropertiesPage(1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":10,"o:term":"dcterms:title","o:label":"Title"}]"""));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var options = await target.ListPropertiesAsync(TestContext.Current.CancellationToken);

        var option = Assert.Single(options);
        Assert.Equal("10", option.PropertyId);
        Assert.Equal("dcterms:title", option.Term);
        Assert.Equal("Title", option.Label);
    }

    [Fact]
    public async Task ListPropertiesAsync_TermFieldAbsent_FallsBackToVocabularyPrefixAndSkipsUnknownVocabulary()
    {
        using var server = WireMockServer.Start();
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":5,"o:prefix":"dcterms"}]"""));
        server
            .Given(PropertiesPage(1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """
                [
                    {"o:id":10,"o:local_name":"title","o:vocabulary":{"o:id":5},"o:label":"Title"},
                    {"o:id":11,"o:local_name":"foo","o:vocabulary":{"o:id":99},"o:label":"Foo"}
                ]
                """));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var options = await target.ListPropertiesAsync(TestContext.Current.CancellationToken);

        var option = Assert.Single(options);
        Assert.Equal("dcterms:title", option.Term);
    }

    [Fact]
    public async Task ListPropertiesAsync_FullFirstPage_ContinuesToSecondPage()
    {
        using var server = WireMockServer.Start();
        var firstPage = JsonSerializer.Serialize(Enumerable.Range(1, 100)
            .Select(i => new { o_id = i, o_term = string.Create(CultureInfo.InvariantCulture, $"vocab:field{i}"), o_label = string.Create(CultureInfo.InvariantCulture, $"Field {i}") })
            .Select(p => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["o:id"] = p.o_id,
                ["o:term"] = p.o_term,
                ["o:label"] = p.o_label,
            }));
        server
            .Given(PropertiesPage(1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(firstPage));
        server
            .Given(PropertiesPage(2))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":101,"o:term":"vocab:last","o:label":"Last"}]"""));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var options = await target.ListPropertiesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(101, options.Count);
        Assert.Contains(options, o => string.Equals(o.Term, "vocab:last", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ListPropertiesAsync_NonSuccessResponse_ReturnsEmptyListWithoutThrowing()
    {
        using var server = WireMockServer.Start();
        server
            .Given(PropertiesPage(1))
            .RespondWith(Response.Create().WithStatusCode(500));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var options = await target.ListPropertiesAsync(TestContext.Current.CancellationToken);

        Assert.Empty(options);
    }
}
