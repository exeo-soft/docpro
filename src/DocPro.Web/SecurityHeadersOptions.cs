namespace DocPro.Web;

/// <summary>How <see cref="SecurityHeaders"/> builds its policy. Bound from the "Security" section.</summary>
public sealed class SecurityHeadersOptions
{
    /// <summary>
    /// Sends the policy as <c>Content-Security-Policy-Report-Only</c>: the browser logs what it
    /// would have blocked and blocks nothing. The way back for a deployment where something the
    /// policy did not foresee (a proxy injecting a script, say) stops the app working.
    /// </summary>
    public bool ContentSecurityPolicyReportOnly { get; init; }

    /// <summary>
    /// Lets the page open WebSockets to any localhost port. Hot reload and browser refresh listen on
    /// a port of their own, which <c>'self'</c> does not cover. Development only.
    /// </summary>
    public bool AllowLocalDevelopmentConnections { get; init; }
}
