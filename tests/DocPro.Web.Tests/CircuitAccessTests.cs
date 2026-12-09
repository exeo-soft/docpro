using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace DocPro.Web.Tests;

/// <summary>
/// Every interactive page requires sign-in and every anonymous page is static, so nobody signed
/// out has any use for a circuit — and each one holds server memory for as long as it lives.
/// </summary>
public sealed class CircuitAccessTests
{
    [Theory]
    [InlineData("/_blazor/negotiate?negotiateVersion=1")]
    [InlineData("/_blazor?id=abc")]
    [InlineData("/_blazor/disconnect")]
    public async Task A_signed_out_caller_cannot_reach_the_circuit_endpoint(string path)
    {
        using var response = await SendAsync(path, signedIn: false);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_user_reaches_it()
    {
        using var response = await SendAsync("/_blazor/negotiate?negotiateVersion=1", signedIn: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/Account/Login")]
    [InlineData("/_framework/blazor.web.js")]
    [InlineData("/_blazorish")]
    public async Task Everything_else_is_left_to_the_rest_of_the_pipeline(string path)
    {
        using var response = await SendAsync(path, signedIn: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendAsync(string path, bool signedIn)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();

        await using var app = builder.Build();

        // As in Program.cs: a bodiless error status is re-executed into the not-found page, which
        // would turn the 401 into whatever that page answers a POST with.
        app.UseStatusCodePagesWithReExecute("/not-found");

        // Stands in for the cookie authentication WebApplication runs first.
        app.Use((context, next) =>
        {
            if (signedIn)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "Test"));
            }

            return next(context);
        });
        app.UseDocProCircuitRequiresSignIn();
        app.Run(context =>
        {
            if (context.Request.Path == "/not-found")
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Task.CompletedTask;
            }

            return context.Response.WriteAsync("reached", ct);
        });

        await app.StartAsync(ct);
        return await app.GetTestClient().PostAsync(path, content: null, ct);
    }
}
