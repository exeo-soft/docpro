namespace DocPro.DynamicForms.Tests;

public sealed class FieldKeyValidatorTests
{
    [Theory]
    [InlineData("topos_ekdosis")]
    [InlineData("arithmos_antitypon")]
    [InlineData("a")]
    [InlineData("a1")]
    [InlineData("a_1_b")]
    public void IsValid_accepts_snake_case_keys(string key) =>
        Assert.True(FieldKeyValidator.IsValid(key));

    [Theory]
    [InlineData("")]
    [InlineData("Topos_Ekdosis")]
    [InlineData("1topos")]
    [InlineData("_topos")]
    [InlineData("topos-ekdosis")]
    [InlineData("topos ekdosis")]
    [InlineData("τόπος")]
    public void IsValid_rejects_invalid_shapes(string key) =>
        Assert.False(FieldKeyValidator.IsValid(key));
}
