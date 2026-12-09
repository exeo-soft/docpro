using System.Globalization;

using DocPro.Publishing;
using DocPro.Publishing.OmekaS;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

public class OmekaSPublishingTargetDryRunTests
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
    public async Task BuildDryRunPreviewAsync_TitleOnlySnapshot_ProducesMinimalPayloadWithoutWarnings()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var snapshot = new DocumentPublishingSnapshot("Πρακτικό 1", [], []);

        var result = await target.BuildDryRunPreviewAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.Empty(result.Warnings);
        Assert.Contains("\"property_id\": 7", result.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("\"o:is_public\": true", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("o:item_set", result.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildDryRunPreviewAsync_LiteralFieldWithLanguage_IncludesLanguageTag()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var fieldValue = new DocumentPublishingFieldValue("dcterms:description", "12", "Literal", CustomVocabId: null, "el", JoinMultipleValues: false, ["Περιγραφή"]);
        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], [fieldValue]);

        var result = await target.BuildDryRunPreviewAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.Empty(result.Warnings);
        Assert.Contains("\"@language\": \"el\"", result.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("dcterms:description", result.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildDryRunPreviewAsync_CustomVocabFieldWithoutCustomVocabId_IsSkippedWithWarning()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var fieldValue = new DocumentPublishingFieldValue("dcterms:subject", "20", "CustomVocab", CustomVocabId: null, Language: null, JoinMultipleValues: false, ["Θέμα Α"]);
        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], [fieldValue]);

        var result = await target.BuildDryRunPreviewAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.Single(result.Warnings);
        Assert.DoesNotContain("dcterms:subject", result.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildDryRunPreviewAsync_MultiSelectField_JoinedProducesOneValueSeparateProducesMany()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var joinedField = new DocumentPublishingFieldValue("dcterms:subject", "20", "Literal", CustomVocabId: null, Language: null, JoinMultipleValues: true, ["A", "B"]);
        var joinedResult = await target.BuildDryRunPreviewAsync(new DocumentPublishingSnapshot("Τίτλος", [], [joinedField]), TestContext.Current.CancellationToken);
        Assert.Contains("\"@value\": \"A, B\"", joinedResult.PayloadJson, StringComparison.Ordinal);

        var separateField = new DocumentPublishingFieldValue("dcterms:subject", "20", "Literal", CustomVocabId: null, Language: null, JoinMultipleValues: false, ["A", "B"]);
        var separateResult = await target.BuildDryRunPreviewAsync(new DocumentPublishingSnapshot("Τίτλος", [], [separateField]), TestContext.Current.CancellationToken);
        Assert.Contains("\"@value\": \"A\"", separateResult.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("\"@value\": \"B\"", separateResult.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestPushAsync_FullSuccess_ReturnsSuccessAndCleansUpProbeItem()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server));

        var snapshot = new DocumentPublishingSnapshot("Τίτλος", [], []);

        var result = await target.TestPushAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Null(result.ErrorMessage);
        Assert.Contains(server.LogEntries, entry =>
            string.Equals(entry.RequestMessage?.Path, "/api/items/42", StringComparison.Ordinal) &&
            string.Equals(entry.RequestMessage?.Method, "DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TestPushAsync_PublicSetting_StillCreatesPrivateProbeItem()
    {
        using var server = WireMockServer.Start();
        StubTitlePropertyLookup(server, 7);
        server
            .Given(AuthenticatedRequest("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"o:id\":42}"));
        server
            .Given(AuthenticatedRequest("/api/items/42").UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(200));

        using var httpClient = new HttpClient();
        var apiClient = new OmekaApiClient(httpClient);
        var target = new OmekaSPublishingTarget(apiClient, ConnectionFor(server) with { PublishAsPublic = true });

        var result = await target.TestPushAsync(new DocumentPublishingSnapshot("Τίτλος", [], []), TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        var post = Assert.Single(server.LogEntries, entry => string.Equals(entry.RequestMessage?.Method, "POST", StringComparison.Ordinal));
        Assert.Contains("\"o:is_public\":false", post.RequestMessage!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestPushAsync_ForbiddenCreate_ReturnsFailureWithoutThrowing()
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

        var result = await target.TestPushAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }
}
