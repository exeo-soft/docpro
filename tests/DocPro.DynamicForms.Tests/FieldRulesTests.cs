namespace DocPro.DynamicForms.Tests;

public sealed class FieldRulesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_returns_None_for_nothing(string? json) =>
        Assert.Same(FieldRules.None, FieldRules.Parse(json));

    [Fact]
    public void Parse_reads_the_four_keywords()
    {
        var rules = FieldRules.Parse("""{"maxLength":50,"minimum":1,"maximum":9.5,"pattern":"^[0-9]+$"}""");

        Assert.Equal(50, rules.MaxLength);
        Assert.Equal(1m, rules.Minimum);
        Assert.Equal(9.5m, rules.Maximum);
        Assert.Equal("^[0-9]+$", rules.Pattern);
    }

    [Fact]
    public void Parse_ignores_keywords_it_does_not_know()
    {
        var rules = FieldRules.Parse("""{"maxLength":50,"multipleOf":3}""");

        Assert.Equal(50, rules.MaxLength);
    }

    /// <summary>
    /// The column is free text an admin typed, so malformed content is expected rather than
    /// exceptional — and a template that cannot be rendered is worse than a rule that is not
    /// enforced.
    /// </summary>
    [Theory]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"maxLength":"fifty"}""")]
    public void Parse_falls_back_to_None_rather_than_throwing(string json) =>
        Assert.Same(FieldRules.None, FieldRules.Parse(json));

    [Fact]
    public void Parse_drops_a_pattern_that_does_not_compile()
    {
        var rules = FieldRules.Parse("""{"maxLength":10,"pattern":"^[0-9"}""");

        Assert.Null(rules.Pattern);
        Assert.Equal(10, rules.MaxLength);
    }
}
