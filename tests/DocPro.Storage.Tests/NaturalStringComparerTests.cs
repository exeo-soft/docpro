using DocPro.Core;

namespace DocPro.Storage.Tests;

public sealed class NaturalStringComparerTests
{
    [Theory]
    [InlineData("p1", "p2")]
    [InlineData("p2", "p10")]
    [InlineData("p1", "p10")]
    public void Compare_orders_numeric_suffixes_naturally(string smaller, string larger)
    {
        Assert.True(NaturalStringComparer.Instance.Compare(smaller, larger) < 0);
        Assert.True(NaturalStringComparer.Instance.Compare(larger, smaller) > 0);
    }

    [Fact]
    public void Compare_is_case_insensitive()
    {
        Assert.Equal(0, NaturalStringComparer.Instance.Compare("ABC", "abc"));
    }

    [Fact]
    public void Compare_sorts_a_list_correctly()
    {
        var items = new List<string> { "p10.jpg", "p1.jpg", "p2.jpg" };

        items.Sort(NaturalStringComparer.Instance);

        Assert.Equal(["p1.jpg", "p2.jpg", "p10.jpg"], items);
    }
}
