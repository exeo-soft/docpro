namespace DocPro.OmekaProbe;

/// <summary>
/// The safety property that makes this tool runnable against a production Omeka: every request
/// that is not a GET is refused <em>before it reaches the network</em>.
/// <para>
/// This is enforced here rather than by convention because <see cref="DocPro.Publishing.OmekaS.OmekaApiClient"/>
/// exposes POST/PUT/DELETE, and <see cref="DocPro.Publishing.OmekaS.OmekaSPublishingTarget"/> has
/// methods that write (<c>TestConnectionAsync</c> creates a probe item, <c>TestPushAsync</c> creates
/// and deletes one, <c>PublishAsync</c> creates permanently). A future edit that calls one of them
/// by mistake fails loudly here instead of quietly mutating somebody's repository.
/// </para>
/// </summary>
internal sealed class ReadOnlyGuardHandler : DelegatingHandler
{
    public ReadOnlyGuardHandler(HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get)
        {
            // Path only, never the query string — that carries key_credential.
            throw new InvalidOperationException(
                $"Read-only guard: refused {request.Method} {request.RequestUri?.AbsolutePath}. " +
                "This tool is only allowed to issue GET requests.");
        }

        return base.SendAsync(request, cancellationToken);
    }
}
