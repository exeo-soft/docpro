using DocPro.Web.Components.Layout;

namespace DocPro.Web.Tests;

public sealed class LayoutProjectTests
{
    [Theory]
    [InlineData("p/archive/documents", "archive")]
    [InlineData("p/archive/admin/storage", "archive")]
    [InlineData("p/archive", "archive")]
    [InlineData("p/archive?status=Draft", "archive")]
    [InlineData("p/archive#top", "archive")]
    [InlineData("p/", null)]
    [InlineData("projects", null)]
    [InlineData("admin/users", null)]
    [InlineData("", null)]
    [InlineData("pp/archive", null)]
    public void Reads_the_project_slug_from_the_address(string path, string? expected)
    {
        Assert.Equal(expected, LayoutProject.SlugOf(path));
    }
}
