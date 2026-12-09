using Microsoft.AspNetCore.Components.Web;

namespace DocPro.Web;

/// <summary>
/// The render modes our pages use.
/// </summary>
public static class DocProRenderModes
{
    /// <summary>
    /// Interactive server rendering with the prerender pass turned off.
    /// </summary>
    /// <remarks>
    /// The stock <see cref="RenderMode.InteractiveServer"/> prerenders, which builds every page
    /// twice: once statically to fill the HTTP response, then again when the circuit opens. Both
    /// passes run <c>OnInitializedAsync</c> / <c>OnParametersSetAsync</c> on a fresh instance, so
    /// every screen issues its queries twice per navigation. Prerendering buys a faster first
    /// paint for anonymous visitors and search engines; every page here sits behind
    /// <c>[Authorize]</c> on an internal network, so it buys us nothing and costs us the second
    /// round of database work.
    /// </remarks>
    public static readonly InteractiveServerRenderMode InteractiveServerNoPrerender = new(prerender: false);
}
