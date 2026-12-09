namespace DocPro.DynamicForms.Tests;

public sealed class MultiSelectValueReaderTests
{
    [Fact]
    public void ReadValues_returns_empty_for_null() =>
        Assert.Empty(MultiSelectValueReader.ReadValues(raw: null));

    [Fact]
    public void ReadValues_wraps_a_single_string_from_before_the_SingleSelect_to_MultiSelect_promotion()
    {
        var result = MultiSelectValueReader.ReadValues("Θεσσαλονίκη");

        Assert.Equal("Θεσσαλονίκη", Assert.Single(result));
    }

    [Fact]
    public void ReadValues_passes_through_an_existing_collection()
    {
        IEnumerable<string> many = ["Αθήνα", "Θεσσαλονίκη"];

        var result = MultiSelectValueReader.ReadValues(many);

        Assert.Equal(many, result, StringComparer.Ordinal);
    }
}
