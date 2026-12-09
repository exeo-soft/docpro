namespace DocPro.Web;

/// <summary>
/// Deployment settings the app can run without but should not, reported once at startup.
/// </summary>
internal static partial class StartupChecks
{
    /// <summary>
    /// <c>AllowedHosts</c> is per deployment — each client has its own hostname — so the shipped
    /// appsettings.json cannot name it, and "*" there means any Host header is accepted. Links the
    /// app builds from the request (Identity's redirects, NavigationManager.BaseUri) then point
    /// wherever the caller said. Set it in the deployment's own configuration, e.g.
    /// <c>AllowedHosts=docpro.example.gr</c> as an environment variable.
    /// </summary>
    public static void WarnIfEveryHostIsAllowed(WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && app.Configuration["AllowedHosts"] is null or "*")
        {
            EveryHostAllowed(app.Logger);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "AllowedHosts is \"*\": any Host header is accepted. Set it to this deployment's hostname.")]
    private static partial void EveryHostAllowed(ILogger logger);
}
