using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Retry;

namespace DocPro.Publishing.OmekaS;

/// <summary>
/// The resilience pipeline around <see cref="OmekaApiClient"/> (PLAN.md §11 pitfall 5).
/// </summary>
public static class OmekaResilience
{
    /// <summary>
    /// Replaces whatever handler the app-wide HTTP defaults already put on this client instead of
    /// stacking a second one on top: nested standard handlers retry each other's retries (4 × 4
    /// attempts per call) and can run into the outer total timeout on their own.
    /// </summary>
    public static IHttpClientBuilder AddOmekaResilienceHandler(this IHttpClientBuilder builder, Action<HttpStandardResilienceOptions>? configure = null)
    {
        // Experimental, but it is the documented way to override the handler ConfigureHttpClientDefaults adds.
#pragma warning disable EXTEXP0001
        builder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.AddStandardResilienceHandler(options =>
        {
            options.Retry.ShouldHandle = ShouldRetryAsync;

            // After ShouldHandle, which DisableFor wraps. A POST creates an item or a media; one
            // that timed out on our side may well have been stored on Omeka's, and resending it
            // makes a duplicate. The outbox retries the operation later instead, after checking
            // what it already recorded. PUT and DELETE are idempotent and keep their retries.
            options.Retry.DisableFor(HttpMethod.Post);

            // The defaults (10s per attempt, 30s in total) are sized for small JSON calls. A media
            // upload is a whole scan — tens of MB over a municipal uplink — and cutting it off at
            // 10s abandons a request Omeka may still complete.
            options.AttemptTimeout.Timeout = AttemptTimeout;
            options.TotalRequestTimeout.Timeout = TotalRequestTimeout;

            // The handler's own validation requires at least twice the attempt timeout.
            options.CircuitBreaker.SamplingDuration = AttemptTimeout * 2;

            configure?.Invoke(options);
        });
        return builder;
    }

    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(2);

    internal static readonly TimeSpan TotalRequestTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The standard transient check, minus Omeka's "no such API resource" 500. That one is an
    /// answer, not a hiccup — the module that adds the resource is not installed — and retrying it
    /// only delays the caller that knows how to read it.
    /// </summary>
    internal static async ValueTask<bool> ShouldRetryAsync(RetryPredicateArguments<HttpResponseMessage> args) =>
        HttpClientResiliencePredicates.IsTransient(args.Outcome)
        && !await IsUnsupportedResourceAsync(args.Outcome.Result, args.Context.CancellationToken);

    /// <summary>
    /// Whether Omeka says it has no API resource by the name the request asked for. Matched on the
    /// quoted resource name, not the sentence: the sentence may be translated, the name is
    /// substituted into it as is.
    /// </summary>
    internal static async Task<bool> IsUnsupportedResourceAsync(HttpResponseMessage? response, CancellationToken cancellationToken)
    {
        if (response is null || response.StatusCode == HttpStatusCode.OK || ResourceName(response.RequestMessage?.RequestUri) is not { } resource)
            return false;

        try
        {
            // Buffered first: a raw connection stream reads once, and HttpClient and the caller still
            // need this body after the pipeline has looked at it.
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            return body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Object
                && errors.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String
                && error.GetString()!.Contains($"\"{resource}\"", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>The path segment after <c>api</c> — <c>/omeka/api/custom_vocabs/5</c> → <c>custom_vocabs</c>.</summary>
    private static string? ResourceName(Uri? uri)
    {
        if (uri is null)
            return null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var api = Array.LastIndexOf(segments, "api");
        return api >= 0 && api + 1 < segments.Length ? Uri.UnescapeDataString(segments[api + 1]) : null;
    }
}
