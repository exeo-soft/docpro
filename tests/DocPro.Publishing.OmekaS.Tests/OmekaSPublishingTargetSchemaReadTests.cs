using System.Globalization;
using System.Text;
using System.Text.Json;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

/// <summary>
/// The strict read behind the schema import (PLAN.md §6.5). The import retires whatever the
/// target does not list, so every test here is about telling "complete" from "short".
/// </summary>
public class OmekaSPublishingTargetSchemaReadTests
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

    private static void RespondJson(WireMockServer server, IRequestBuilder request, string body) =>
        server.Given(request).RespondWith(Response.Create().WithStatusCode(200).WithBody(body, encoding: Encoding.UTF8));

    /// <summary>
    /// A minimal, healthy instance: one item set, one vocab, one template over dcterms. With
    /// <paramref name="templateUsesCustomVocab"/> off, dcterms:language is a plain literal instead.
    /// </summary>
    private static void GivenHealthySchema(WireMockServer server, bool templateUsesCustomVocab = true)
    {
        var languageDataType = templateUsesCustomVocab ? "\"customvocab:7\"" : "[\"literal\"]";
        RespondJson(server, AuthenticatedRequest("/api/vocabularies").UsingGet(), """[{"o:id":1,"o:prefix":"dcterms"}]""");
        RespondJson(server, Page("/api/item_sets", 1), """[{"o:id":301,"o:title":"Πρακτικά"}]""");
        RespondJson(server, Page("/api/custom_vocabs", 1), """[{"o:id":7,"o:label":"Γλώσσες","o:terms":"Ελληνικά\nΑγγλικά"}]""");
        RespondJson(server, Page("/api/properties", 1),
            """
            [
                {"o:id":1,"o:term":"dcterms:title","o:label":"Title"},
                {"o:id":4,"o:term":"dcterms:description","o:label":"Description"},
                {"o:id":12,"o:term":"dcterms:language","o:label":"Language"},
                {"o:id":7,"o:term":"dcterms:date","o:label":"Date"}
            ]
            """);
        RespondJson(server, Page("/api/resource_templates", 1),
            $$"""
            [{
                "o:id":5,
                "o:label":"Πρακτικό",
                "o:resource_template_property":[
                    {"o:property":{"o:id":1},"o:is_required":true,"o:data_type":["literal"]},
                    {"o:property":{"o:id":4},"o:alternate_label":"Περίληψη","o:is_required":false,"o:data_type":[]},
                    {"o:property":{"o:id":12},"o:data_type":{{languageDataType}}},
                    {"o:property":{"o:id":7},"o:data_type":null}
                ]
            }]
            """);
    }

    /// <summary>Both the paged read and the follow-up probe get the same error body.</summary>
    private static void GivenCustomVocabsError(WireMockServer server, string body)
    {
        var response = Response.Create().WithStatusCode(500).WithBody(body, encoding: Encoding.UTF8);
        server.Given(Page("/api/custom_vocabs", 1)).RespondWith(response);
        server.Given(AuthenticatedRequest("/api/custom_vocabs").UsingGet().WithParam("per_page", "1")).RespondWith(response);
    }

    [Fact]
    public async Task ReadSchemaAsync_HealthyInstance_ReturnsAllThreeParts()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Null(result.ErrorMessage);
        var schema = Assert.IsType<PublishingSchema>(result.Schema);
        Assert.Equal("301", Assert.Single(schema.ItemSets).ExternalId);
        Assert.Equal(["Ελληνικά", "Αγγλικά"], Assert.Single(schema.Vocabularies).Terms);
        var template = Assert.Single(schema.Templates);
        Assert.Equal("5", template.ExternalId);
        Assert.Equal(4, template.Properties.Count);
    }

    /// <summary>
    /// Newer Omeka S sends <c>o:data_type</c> as an array, older versions as a single string, and
    /// "any type" as null or an empty array — all four shapes come through.
    /// </summary>
    [Fact]
    public async Task ReadSchemaAsync_TemplateProperties_CarryRequiredFlagAndEveryDataTypeShape()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        var properties = Assert.Single(result.Schema!.Templates).Properties;
        Assert.True(properties[0].IsRequired);
        Assert.Equal(["literal"], properties[0].DataTypes);
        Assert.False(properties[1].IsRequired);
        Assert.Equal("Περίληψη", properties[1].Label);
        Assert.Empty(properties[1].DataTypes);
        Assert.Equal(["customvocab:7"], properties[2].DataTypes);
        Assert.False(properties[2].IsRequired);
        Assert.Empty(properties[3].DataTypes);
    }

    /// <summary>
    /// The lenient discovery read would hand back page 1 here; the import must not, or it would
    /// retire every category that lives on page 2.
    /// </summary>
    [Fact]
    public async Task ReadSchemaAsync_SecondPageOfItemSetsFails_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        var fullPage = JsonSerializer.Serialize(Enumerable.Range(1, 100)
            .Select(id => new Dictionary<string, object>(StringComparer.Ordinal) { ["o:id"] = id, ["o:title"] = $"Set {id}" }));
        RespondJson(server, Page("/api/item_sets", 1), fullPage);
        server.Given(Page("/api/item_sets", 2)).RespondWith(Response.Create().WithStatusCode(500));
        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ReadSchemaAsync(TestContext.Current.CancellationToken);
        var lenient = await target.ListItemSetsAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.Schema);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(lenient);
    }

    [Fact]
    public async Task ReadSchemaAsync_CustomVocabsFailWhileTemplateUsesThem_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        server.Given(Page("/api/custom_vocabs", 1)).RespondWith(Response.Create().WithStatusCode(500));
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.Schema);
    }

    /// <summary>
    /// A fresh install without the Custom Vocab module has no such resource. That means "no
    /// vocabs", not a failed read — this is the exact body a real Omeka S returns.
    /// </summary>
    [Fact]
    public async Task ReadSchemaAsync_CustomVocabModuleNotInstalled_SucceedsWithNoVocabularies()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        GivenCustomVocabsError(server, """{"errors":{"error":"The API does not support the \u0022custom_vocabs\u0022 resource."}}""");
        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ReadSchemaAsync(TestContext.Current.CancellationToken);
        var listed = await target.ListVocabulariesAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Empty(result.Schema!.Vocabularies);
        Assert.Single(result.Schema.Templates);
        Assert.Empty(listed);
    }

    /// <summary>Some other error on the same resource is still a failed read while a template needs the terms.</summary>
    [Fact]
    public async Task ReadSchemaAsync_CustomVocabsFailWithAnotherErrorWhileTemplateUsesThem_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        GivenCustomVocabsError(server, """{"errors":{"error":"SQLSTATE[HY000] [2002] Connection refused"}}""");
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
    }

    /// <summary>
    /// No template uses a custom vocab, so whatever the instance answers for the resource — an
    /// HTML error page, a 404, a bare 500 — is no reason to block the import. Vocabularies are
    /// never retired, so an empty list cannot delete anything.
    /// </summary>
    [Theory]
    [InlineData(500, "")]
    [InlineData(404, "<html><body>Page not found</body></html>")]
    [InlineData(500, "{\"errors\":{\"error\":\"Something else went wrong\"}}")]
    public async Task ReadSchemaAsync_CustomVocabsFailAndNoTemplateUsesThem_SucceedsWithNoVocabularies(int statusCode, string body)
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server, templateUsesCustomVocab: false);
        var response = Response.Create().WithStatusCode(statusCode).WithBody(body, encoding: Encoding.UTF8);
        server.Given(Page("/api/custom_vocabs", 1)).RespondWith(response);
        server.Given(AuthenticatedRequest("/api/custom_vocabs").UsingGet().WithParam("per_page", "1")).RespondWith(response);
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Empty(result.Schema!.Vocabularies);
        Assert.Single(result.Schema.Templates);
    }

    /// <summary>
    /// Without the property list a template's fields cannot be named, and a template read with no
    /// fields would deprecate every imported field on the next version.
    /// </summary>
    [Fact]
    public async Task ReadSchemaAsync_PropertiesFail_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        server.Given(Page("/api/properties", 1)).RespondWith(Response.Create().WithStatusCode(500));
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
    }

    /// <summary>
    /// Discovery tolerates a missing vocabulary list (it only feeds the <c>o:local_name</c>
    /// fallback); the strict read does not, since it would silently drop those properties.
    /// </summary>
    [Fact]
    public async Task ReadSchemaAsync_VocabularyPrefixesFail_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        server.Given(AuthenticatedRequest("/api/vocabularies").UsingGet()).RespondWith(Response.Create().WithStatusCode(500));
        using var httpClient = new HttpClient();
        var target = TargetFor(server, httpClient);

        var result = await target.ReadSchemaAsync(TestContext.Current.CancellationToken);
        var lenient = await target.ListResourceTemplatesAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Single(lenient);
    }

    [Fact]
    public async Task ReadSchemaAsync_ResourceTemplatesFail_FailsTheWholeRead()
    {
        using var server = WireMockServer.Start();
        GivenHealthySchema(server);
        server.Given(Page("/api/resource_templates", 1)).RespondWith(Response.Create().WithStatusCode(500));
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
    }

    /// <summary>An instance that genuinely has nothing yet is a complete answer, not a failure.</summary>
    [Fact]
    public async Task ReadSchemaAsync_EmptyInstance_SucceedsWithEmptyLists()
    {
        using var server = WireMockServer.Start();
        RespondJson(server, AuthenticatedRequest("/api/vocabularies").UsingGet(), "[]");
        RespondJson(server, Page("/api/item_sets", 1), "[]");
        RespondJson(server, Page("/api/custom_vocabs", 1), "[]");
        RespondJson(server, Page("/api/properties", 1), "[]");
        RespondJson(server, Page("/api/resource_templates", 1), "[]");
        using var httpClient = new HttpClient();

        var result = await TargetFor(server, httpClient).ReadSchemaAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Empty(result.Schema!.ItemSets);
        Assert.Empty(result.Schema.Vocabularies);
        Assert.Empty(result.Schema.Templates);
    }
}
