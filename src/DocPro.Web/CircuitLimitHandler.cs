using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace DocPro.Web;

/// <summary>
/// Refuses a circuit once its user already has <see cref="OpenCircuits.PerUserLimit"/> open.
/// </summary>
/// <remarks>
/// <para>
/// Throwing from <see cref="OnCircuitOpenedAsync"/> tears the circuit down before any page
/// renders. The refused tab shows the app's ordinary error bar: pages are interactive one by one,
/// so there is no interactive layout above them in which a dedicated message could appear. The
/// refusal is logged with the user's name.
/// </para>
/// <para>
/// Counting here rather than when the page is requested is what keeps a reload honest: the
/// reloaded page's request arrives while the old circuit is still alive, but the new circuit only
/// opens after the old page has unloaded and let its own circuit go.
/// </para>
/// </remarks>
internal sealed partial class CircuitLimitHandler(
    OpenCircuits openCircuits,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<CircuitLimitHandler> logger) : CircuitHandler
{
    /// <summary>Set only once this circuit has been counted, so only a counted circuit is released.</summary>
    private string? _countedFor;

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;

        // CircuitAccess already turns signed-out callers away at /_blazor; this is the second lock.
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("A circuit was opened without a signed-in user.");

        if (!openCircuits.TryOpen(userId))
        {
            CircuitRefused(logger, user.Identity?.Name ?? userId, OpenCircuits.PerUserLimit);
            throw new InvalidOperationException(
                $"The user already has {OpenCircuits.PerUserLimit} circuits open; this one is refused.");
        }

        _countedFor = userId;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (_countedFor is { } userId)
        {
            openCircuits.Close(userId);
            _countedFor = null;
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Refused a circuit for {User}: already at the limit of {Limit} open circuits.")]
    private static partial void CircuitRefused(ILogger logger, string user, int limit);
}
