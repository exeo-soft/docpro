using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging.Abstractions;

namespace DocPro.Web.Tests;

/// <summary>
/// One account — or one stolen cookie — opening circuits without end would hold server memory
/// for each of them. Ten tabs is more than anyone cataloguing uses.
/// </summary>
public sealed class CircuitLimitTests
{
    [Fact]
    public void A_user_can_open_circuits_up_to_the_limit_and_no_further()
    {
        var open = new OpenCircuits();

        for (var i = 0; i < OpenCircuits.PerUserLimit; i++)
        {
            Assert.True(open.TryOpen("user-1"));
        }

        Assert.False(open.TryOpen("user-1"));
        Assert.Equal(OpenCircuits.PerUserLimit, open.CountFor("user-1"));
    }

    [Fact]
    public void Closing_one_frees_its_place()
    {
        var open = FilledFor("user-1");

        open.Close("user-1");

        Assert.True(open.TryOpen("user-1"));
    }

    [Fact]
    public void Each_user_has_their_own_allowance()
    {
        var open = FilledFor("user-1");

        Assert.True(open.TryOpen("user-2"));
    }

    [Fact]
    public void A_user_with_nothing_open_holds_no_entry()
    {
        var open = new OpenCircuits();
        open.TryOpen("user-1");

        open.Close("user-1");

        Assert.Equal(0, open.CountFor("user-1"));
        Assert.Equal(0, open.TrackedUsers);
    }

    [Fact]
    public async Task The_handler_counts_a_circuit_while_it_is_open()
    {
        var open = new OpenCircuits();
        var handler = Handler(open, SignedIn("user-1"));

        await handler.OnCircuitOpenedAsync(null!, TestContext.Current.CancellationToken);
        Assert.Equal(1, open.CountFor("user-1"));

        await handler.OnCircuitClosedAsync(null!, TestContext.Current.CancellationToken);
        Assert.Equal(0, open.CountFor("user-1"));
    }

    /// <summary>Thrown from OnCircuitOpenedAsync, the circuit is torn down before any page renders.</summary>
    [Fact]
    public async Task A_circuit_beyond_the_limit_is_refused()
    {
        var open = FilledFor("user-1");
        var handler = Handler(open, SignedIn("user-1"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.OnCircuitOpenedAsync(null!, TestContext.Current.CancellationToken));
        Assert.Equal(OpenCircuits.PerUserLimit, open.CountFor("user-1"));
    }

    /// <summary>A refused circuit was never counted, so closing it must not free someone else's place.</summary>
    [Fact]
    public async Task Closing_a_refused_circuit_releases_nothing()
    {
        var open = FilledFor("user-1");
        var handler = Handler(open, SignedIn("user-1"));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.OnCircuitOpenedAsync(null!, TestContext.Current.CancellationToken));

        await handler.OnCircuitClosedAsync(null!, TestContext.Current.CancellationToken);

        Assert.Equal(OpenCircuits.PerUserLimit, open.CountFor("user-1"));
    }

    /// <summary>The /_blazor sign-in check is the door; this is the second lock behind it.</summary>
    [Fact]
    public async Task An_anonymous_circuit_is_refused()
    {
        var handler = Handler(new OpenCircuits(), new ClaimsPrincipal(new ClaimsIdentity()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.OnCircuitOpenedAsync(null!, TestContext.Current.CancellationToken));
    }

    private static OpenCircuits FilledFor(string userId)
    {
        var open = new OpenCircuits();
        for (var i = 0; i < OpenCircuits.PerUserLimit; i++)
        {
            open.TryOpen(userId);
        }

        return open;
    }

    private static CircuitLimitHandler Handler(OpenCircuits open, ClaimsPrincipal user) =>
        new(open, new FixedAuthenticationState(user), NullLogger<CircuitLimitHandler>.Instance);

    private static ClaimsPrincipal SignedIn(string userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Name, userId + "@example.gr")], "Test"));

    private sealed class FixedAuthenticationState(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }
}
