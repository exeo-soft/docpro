using DocPro.Web.Components.Projects;

namespace DocPro.Web.Tests;

/// <summary>
/// Spec final-review item 1: Blazor can reuse an interactive page instance across enhanced
/// navigation to the same page type, so the page's own decision about when that reuse is unsafe
/// (a different project) has to be right regardless of what the rest of the pipeline does.
/// </summary>
public sealed class ProjectPageBaseTests
{
    [Fact]
    public void First_entry_never_needs_a_reload()
    {
        Assert.False(ProjectPageBase.MustReload(enteredProjectId: null, currentSlug: null, incomingSlug: "archive"));
    }

    [Fact]
    public void Same_slug_different_case_does_not_need_a_reload()
    {
        Assert.False(ProjectPageBase.MustReload(enteredProjectId: 4, currentSlug: "archive", incomingSlug: "ARCHIVE"));
    }

    [Fact]
    public void Same_slug_re_navigation_within_the_project_does_not_need_a_reload()
    {
        Assert.False(ProjectPageBase.MustReload(enteredProjectId: 4, currentSlug: "archive", incomingSlug: "archive"));
    }

    [Fact]
    public void A_different_slug_after_entry_needs_a_reload()
    {
        Assert.True(ProjectPageBase.MustReload(enteredProjectId: 4, currentSlug: "archive", incomingSlug: "other"));
    }
}
