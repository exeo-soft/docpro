using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace DocPro.Web;

/// <summary>
/// The request limits the app enforces.
/// </summary>
/// <remarks>
/// Being Blazor Server bounds what any of this can do. The limiter sees the first document GET, the
/// Identity pages and the two file endpoints; everything a cataloguer does once the page is up
/// travels as SignalR frames over one open circuit, which no request-based limiter inspects. What
/// is here guards the doors, not the rooms. Circuits are rationed separately: none for signed-out
/// callers (<see cref="CircuitAccess"/>) and a per-user ceiling (<see cref="CircuitLimitHandler"/>).
/// </remarks>
internal static partial class RateLimiting
{
    /// <summary>Applied by name to the <c>/files</c> endpoints in Program.cs.</summary>
    public const string FilesPolicy = "files";

    /// <summary>
    /// Credential endpoints, per calling address. Identity's lockout stops someone working through
    /// one account's passwords; it does nothing about one password tried across many accounts,
    /// which is what this catches.
    ///
    /// The allowance is deliberately loose. These deployments sit inside a government network where
    /// a whole floor can share one outbound address, so a tight per-address budget would turn away
    /// the 09:00 sign-in rush and leave the attacker — who only needs to be patient — unbothered.
    /// A hundred in five minutes is invisible to a room full of cataloguers and still costs a
    /// scripted sprayer three orders of magnitude.
    /// </summary>
    private const int AccountPermitLimit = 100;
    private const int AccountSegments = 5;
    private static readonly TimeSpan AccountWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Each file request is a read off the share (or, for FTPS/SFTP, a login and a download), so a
    /// concurrency cap with a deep queue paces a burst of them rather than refusing it: a rejected
    /// request is a broken image in the viewer. The cap is per user, so one person paging quickly
    /// through a large record cannot starve everybody else's.
    /// </summary>
    private const int FilesConcurrencyLimit = 10;
    private const int FilesQueueLimit = 200;

    private const string Unlimited = "unlimited";

    public static IServiceCollection AddDocProRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            // A global partitioner rather than RequireRateLimiting on the endpoint, because
            // /Account/Login is a Razor component served by MapRazorComponents along with every
            // other page — there is no endpoint of its own to hang a policy on.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(PartitionAccount);

            options.AddPolicy(FilesPolicy, context => RateLimitPartition.GetConcurrencyLimiter(
                context.User.Identity?.Name ?? ClientKey(context),
                _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = FilesConcurrencyLimit,
                    QueueLimit = FilesQueueLimit,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                }));

            options.OnRejected = OnRejectedAsync;
        });

    private static RateLimitPartition<string> PartitionAccount(HttpContext context)
    {
        // Signed-in traffic is not what this is for. /Account/Manage is ordinary browsing, and the
        // attack the limit exists against is by definition unauthenticated.
        if (context.User.Identity?.IsAuthenticated == true || !IsAccountPath(context))
        {
            return RateLimitPartition.GetNoLimiter(Unlimited);
        }

        // Sliding rather than fixed: a fixed window lets a sprayer spend the whole budget in the
        // last second of one window and the whole of the next immediately after, at twice the rate
        // the number claims.
        return RateLimitPartition.GetSlidingWindowLimiter(ClientKey(context), _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = AccountPermitLimit,
            Window = AccountWindow,
            SegmentsPerWindow = AccountSegments,
            QueueLimit = 0,
        });
    }

    private static bool IsAccountPath(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/Account", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The connection's own address, not a forwarded header: nothing in the pipeline calls
    /// UseForwardedHeaders, so an X-Forwarded-For here is whatever the caller chose to write, and
    /// keying on it would let one client mint unlimited buckets. Should the app ever move behind a
    /// reverse proxy, this and UseForwardedHeaders have to change together.
    /// </summary>
    private static string ClientKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter =
                ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }
        else if (IsAccountPath(context.HttpContext))
        {
            // A window with no queue refuses on the synchronous path, and that lease carries no
            // RetryAfter to read. One segment is when the oldest permits start coming back, so it
            // is the honest answer. The files policy is left without a header on purpose: its
            // queue drains as each read finishes, and no fixed number describes that.
            response.Headers.RetryAfter =
                ((int)(AccountWindow / AccountSegments).TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        RequestRejected(
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimiting)),
            context.HttpContext.Request.Path,
            ClientKey(context.HttpContext));

        // The body, and with it the Content-Type, is what keeps UseStatusCodePagesWithReExecute out
        // of this: left bodiless, a 429 is re-executed into /not-found and the caller is told the
        // page does not exist rather than that they asked too often.
        response.ContentType = "text/plain; charset=utf-8";
        return new ValueTask(response.WriteAsync("Too many requests.", cancellationToken));
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Rate limit rejected a request to {Path} from {Client}.")]
    private static partial void RequestRejected(ILogger logger, string path, string client);
}
