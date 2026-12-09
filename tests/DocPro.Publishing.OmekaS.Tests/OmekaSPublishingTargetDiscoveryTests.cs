using System.Globalization;
using System.Text;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

/// <summary>
/// The read half of the target: what the admin screens offer when Omeka owns the structure and
/// DocPro only links to it. Nothing here writes.
/// </summary>
public class OmekaSPublishingTargetDiscoveryTests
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

    private static IRequestBuilder Page(string path, int page) =>
        AuthenticatedRequest(path).UsingGet()
            .WithParam("page", page.ToString(CultureInfo.InvariantCulture))
            .WithParam("per_page", "100");

    private static OmekaSPublishingTarget TargetFor(WireMockServer server, HttpClient httpClient) =>
        new(new OmekaApiClient(httpClient), ConnectionFor(server));

    [Fact]
    public async Task ListItemSetsAsync_UsesResourceTitle()
    {
        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/item_sets", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":301,"o:title":"Πρακτικά"},{"o:id":302,"o:title":"Εγκύκλιοι"}]""",
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var itemSets = await TargetFor(server, httpClient).ListItemSetsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, itemSets.Count);
        Assert.Equal("301", itemSets[0].ExternalId);
        Assert.Equal("Πρακτικά", itemSets[0].Name);
    }

    /// <summary>
    /// An item set created through the API without a resource template has no <c>o:title</c> at
    /// all — including anything the retired provisioning path put there before the switch to
    /// discovery.
    /// </summary>
    [Fact]
    public async Task ListItemSetsAsync_NoResourceTitle_FallsBackToDctermsTitle()
    {
        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/item_sets", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":301,"dcterms:title":[{"type":"literal","property_id":1,"@value":"Συλλογή"}]}]""",
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var itemSet = Assert.Single(await TargetFor(server, httpClient).ListItemSetsAsync(TestContext.Current.CancellationToken));

        Assert.Equal("301", itemSet.ExternalId);
        Assert.Equal("Συλλογή", itemSet.Name);
    }

    /// <summary>PLAN.md §11 pitfall 1 — a full first page means there is a second one.</summary>
    [Fact]
    public async Task ListItemSetsAsync_MoreThanOnePage_KeepsPagingUntilShort()
    {
        var fullPage = string.Concat(
            "[",
            string.Join(',', Enumerable.Range(1, 100).Select(id => string.Create(CultureInfo.InvariantCulture, $$"""{"o:id":{{id}},"o:title":"Set {{id}}"}"""))),
            "]");

        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/item_sets", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(fullPage));
        server
            .Given(Page("/api/item_sets", 2))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("""[{"o:id":101,"o:title":"Set 101"}]"""));

        using var httpClient = new HttpClient();

        var itemSets = await TargetFor(server, httpClient).ListItemSetsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(101, itemSets.Count);
        Assert.Equal("101", itemSets[^1].ExternalId);
    }

    [Fact]
    public async Task ListItemSetsAsync_EndpointFails_ReturnsEmptyRatherThanThrowing()
    {
        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/item_sets", 1))
            .RespondWith(Response.Create().WithStatusCode(500));

        using var httpClient = new HttpClient();

        Assert.Empty(await TargetFor(server, httpClient).ListItemSetsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ListVocabulariesAsync_SplitsNewlineSeparatedTerms()
    {
        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/custom_vocabs", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":7,"o:label":"Γλώσσες","o:terms":"ελληνικά\nαγγλικά\n\n  γαλλικά  "}]""",
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var vocabulary = Assert.Single(await TargetFor(server, httpClient).ListVocabulariesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("7", vocabulary.ExternalId);
        Assert.Equal("Γλώσσες", vocabulary.Name);
        Assert.Equal(["ελληνικά", "αγγλικά", "γαλλικά"], vocabulary.Terms);
    }

    /// <summary>A URI- or item-backed custom vocab still exists; it just has no literal values to offer.</summary>
    [Fact]
    public async Task ListVocabulariesAsync_NoTermsList_ReturnsVocabularyWithNoTerms()
    {
        using var server = WireMockServer.Start();
        server
            .Given(Page("/api/custom_vocabs", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":8,"o:label":"Τόποι","o:item_set":{"o:id":301}}]""",
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var vocabulary = Assert.Single(await TargetFor(server, httpClient).ListVocabulariesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("Τόποι", vocabulary.Name);
        Assert.Empty(vocabulary.Terms);
    }

    [Fact]
    public async Task ListResourceTemplatesAsync_ResolvesPropertyIdsToTermsAndPrefersAlternateLabel()
    {
        using var server = WireMockServer.Start();
        StubProperties(server);
        server
            .Given(Page("/api/resource_templates", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """
                [{"o:id":9,"o:label":"Τεκμήριο","o:resource_template_property":[
                    {"o:property":{"o:id":1},"o:alternate_label":"Τίτλος"},
                    {"o:property":{"o:id":2},"o:alternate_label":null}]}]
                """,
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var template = Assert.Single(await TargetFor(server, httpClient).ListResourceTemplatesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("9", template.ExternalId);
        Assert.Equal("Τεκμήριο", template.Label);
        Assert.Equal(2, template.Properties.Count);

        Assert.Equal("dcterms:title", template.Properties[0].Term);
        Assert.Equal("Τίτλος", template.Properties[0].Label);

        // No alternate label, so the vocabulary's own label survives.
        Assert.Equal("dcterms:description", template.Properties[1].Term);
        Assert.Equal("Description", template.Properties[1].Label);
    }

    /// <summary>"Only the Dublin Core fields for each item type" — the filter the form builder applies.</summary>
    [Fact]
    public async Task ListResourceTemplatesAsync_IsDublinCore_SeparatesDctermsFromOtherVocabularies()
    {
        using var server = WireMockServer.Start();
        StubProperties(server);
        server
            .Given(Page("/api/resource_templates", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """
                [{"o:id":9,"o:label":"Τεκμήριο","o:resource_template_property":[
                    {"o:property":{"o:id":1}},
                    {"o:property":{"o:id":3}}]}]
                """,
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var template = Assert.Single(await TargetFor(server, httpClient).ListResourceTemplatesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(2, template.Properties.Count);
        var dublinCore = Assert.Single(template.Properties, property => property.IsDublinCore);
        Assert.Equal("dcterms:title", dublinCore.Term);
        Assert.Equal("bibo", Assert.Single(template.Properties, property => !property.IsDublinCore).Prefix);
    }

    /// <summary>A template can outlive the vocabulary it points at; a dangling id is skipped, not invented.</summary>
    [Fact]
    public async Task ListResourceTemplatesAsync_UnknownPropertyId_IsSkipped()
    {
        using var server = WireMockServer.Start();
        StubProperties(server);
        server
            .Given(Page("/api/resource_templates", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """[{"o:id":9,"o:label":"Τεκμήριο","o:resource_template_property":[{"o:property":{"o:id":999}}]}]""",
                encoding: Encoding.UTF8));

        using var httpClient = new HttpClient();

        var template = Assert.Single(await TargetFor(server, httpClient).ListResourceTemplatesAsync(TestContext.Current.CancellationToken));

        Assert.Empty(template.Properties);
    }

    private static void StubProperties(WireMockServer server)
    {
        server
            .Given(AuthenticatedRequest("/api/vocabularies").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBody("[]"));
        server
            .Given(Page("/api/properties", 1))
            .RespondWith(Response.Create().WithStatusCode(200).WithBody(
                """
                [{"o:id":1,"o:term":"dcterms:title","o:label":"Title"},
                 {"o:id":2,"o:term":"dcterms:description","o:label":"Description"},
                 {"o:id":3,"o:term":"bibo:issue","o:label":"Issue"}]
                """));
    }
}
