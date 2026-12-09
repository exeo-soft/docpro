using DocPro.Data.Cataloguing;
using DocPro.Web.Services;

namespace DocPro.Web.Tests;

/// <summary>Spec §5.6: a copied record carries one project's categories and fields, so it only pastes inside that project.</summary>
public sealed class DocumentClipboardTests
{
    private static readonly DocumentClipboardEntry Entry =
        new("Πρακτικό", new DocumentClassification(1, null, 1), null, null, null, new CustomFieldValues());

    [Fact]
    public void A_copy_made_in_one_project_is_not_offered_in_another()
    {
        var clipboard = new DocumentClipboard();

        clipboard.Set("cat", projectId: 1, Entry);

        Assert.Same(Entry, clipboard.Get("cat", projectId: 1));
        Assert.Null(clipboard.Get("cat", projectId: 2));
    }

    [Fact]
    public void Each_user_has_their_own_clipboard()
    {
        var clipboard = new DocumentClipboard();

        clipboard.Set("cat", projectId: 1, Entry);

        Assert.Null(clipboard.Get("other", projectId: 1));
        Assert.Null(clipboard.Get(null, projectId: 1));
    }
}
