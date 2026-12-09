using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace DocPro.Publishing.OmekaS.Tests;

/// <summary>
/// The pipeline as the app registers it: app-wide defaults that already add a standard handler
/// (ServiceDefaults), then the Omeka client's own. Requests are counted at the server, so a
/// second nested handler or a retried "not supported" answer both show up as extra calls.
/// </summary>
public class OmekaResilienceTests
{
    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
        services.AddHttpClient<OmekaApiClient>().AddOmekaResilienceHandler(options =>
        {
            options.Retry.Delay = TimeSpan.Zero;
            options.Retry.UseJitter = false;
        });
        return services.BuildServiceProvider();
    }

    private static async Task<HttpStatusCode> GetCustomVocabsAsync(WireMockServer server, string body)
    {
        server.Given(Request.Create().WithPath("/api/custom_vocabs").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(500).WithBody(body, encoding: Encoding.UTF8));

        await using var services = BuildServices();
        var client = services.GetRequiredService<OmekaApiClient>();
        using var response = await client.GetAsync(new OmekaConnectionSettings(server.Url!, "id", "credential"), "api/custom_vocabs", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Fact]
    public async Task UnsupportedResource_IsNotRetried()
    {
        using var server = WireMockServer.Start();

        var status = await GetCustomVocabsAsync(server, """{"errors":{"error":"The API does not support the \u0022custom_vocabs\u0022 resource."}}""");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Single(server.LogEntries);
    }

    /// <summary>One handler's worth of attempts (1 + 3 retries), not a nested 4 × 4.</summary>
    [Fact]
    public async Task OtherServerError_IsRetriedByASingleHandler()
    {
        using var server = WireMockServer.Start();

        var status = await GetCustomVocabsAsync(server, """{"errors":{"error":"SQLSTATE[HY000] [2002] Connection refused"}}""");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal(4, server.LogEntries.Count);
    }

    /// <summary>A POST that failed on our side may have created the item on Omeka's; resending it duplicates it.</summary>
    [Fact]
    public async Task Post_ServerError_IsNotRetried()
    {
        using var server = WireMockServer.Start();
        server.Given(Request.Create().WithPath("/api/items").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(503));

        await using var services = BuildServices();
        var client = services.GetRequiredService<OmekaApiClient>();
        using var response = await client.PostAsync(new OmekaConnectionSettings(server.Url!, "id", "credential"), "api/items", new { }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(server.LogEntries);
    }

    /// <summary>PUT replaces the item wholesale, so sending it twice is harmless — it keeps its retries.</summary>
    [Fact]
    public async Task Put_ServerError_IsStillRetried()
    {
        using var server = WireMockServer.Start();
        server.Given(Request.Create().WithPath("/api/items/7").UsingPut())
            .RespondWith(Response.Create().WithStatusCode(503));

        await using var services = BuildServices();
        var client = services.GetRequiredService<OmekaApiClient>();
        using var response = await client.PutAsync(new OmekaConnectionSettings(server.Url!, "id", "credential"), "api/items/7", new { }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(4, server.LogEntries.Count);
    }
}
