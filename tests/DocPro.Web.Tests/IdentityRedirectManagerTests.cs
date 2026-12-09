using DocPro.Web.Components.Account;

namespace DocPro.Web.Tests;

/// <summary>
/// The ReturnUrl that Login and the two-factor pages redirect to after signing in comes straight
/// from the query string, so whatever it says must land on a page of this app.
/// </summary>
public class IdentityRedirectManagerTests
{
    private const string BaseUri = "https://docpro.example.gr/";

    [Theory]
    [InlineData("/documents/5", "https://docpro.example.gr/documents/5")]
    [InlineData("documents/5?tab=files", "https://docpro.example.gr/documents/5?tab=files")]
    [InlineData("https://docpro.example.gr/Account/Manage", "https://docpro.example.gr/Account/Manage")]
    [InlineData("", BaseUri)]
    [InlineData(null, BaseUri)]
    public void A_local_address_is_kept(string? returnUrl, string expected) =>
        Assert.Equal(expected, IdentityRedirectManager.ToLocalUri(BaseUri, returnUrl));

    /// <summary>The first one is a well-formed relative URI, which is all the template used to check.</summary>
    [Theory]
    [InlineData("//evil.example/login")]
    [InlineData("https://evil.example/login")]
    [InlineData("https://docpro.example.gr.evil.example/")]
    [InlineData("javascript:alert(1)")]
    public void Anything_else_goes_to_the_home_page(string returnUrl) =>
        Assert.Equal(BaseUri, IdentityRedirectManager.ToLocalUri(BaseUri, returnUrl));

    /// <summary>
    /// Passed through as is, browsers read <c>/\evil.example</c> as <c>//evil.example</c>. Resolved
    /// here first, it becomes a path on this host, and the absolute URL leaves the browser nothing
    /// to reinterpret.
    /// </summary>
    [Fact]
    public void A_backslash_cannot_smuggle_in_another_host() =>
        Assert.Equal(new Uri(BaseUri).Host, new Uri(IdentityRedirectManager.ToLocalUri(BaseUri, @"/\evil.example/login")).Host);

    /// <summary>Hosted under a path base, the rest of the host is not this app either.</summary>
    [Fact]
    public void Under_a_path_base_the_rest_of_the_host_is_not_local()
    {
        const string underPathBase = "https://intranet.example.gr/docpro/";

        Assert.Equal(underPathBase, IdentityRedirectManager.ToLocalUri(underPathBase, "/other-app"));
        Assert.Equal("https://intranet.example.gr/docpro/documents", IdentityRedirectManager.ToLocalUri(underPathBase, "documents"));
    }
}
