namespace DocPro.DynamicForms.Tests;

public sealed class FieldTypeCompatibilityTests
{
    [Theory]
    [InlineData(FieldType.Text, FieldType.MultilineText)]
    [InlineData(FieldType.SingleSelect, FieldType.MultiSelect)]
    public void CanChangeType_allows_safe_widenings(FieldType from, FieldType to) =>
        Assert.True(FieldTypeCompatibility.CanChangeType(from, to));

    [Theory]
    [InlineData(FieldType.Text, FieldType.Number)]
    [InlineData(FieldType.MultilineText, FieldType.Text)]
    [InlineData(FieldType.MultiSelect, FieldType.SingleSelect)]
    [InlineData(FieldType.Number, FieldType.Date)]
    [InlineData(FieldType.Boolean, FieldType.Text)]
    public void CanChangeType_rejects_unsafe_changes(FieldType from, FieldType to) =>
        Assert.False(FieldTypeCompatibility.CanChangeType(from, to));

    [Theory]
    [InlineData(FieldType.Text)]
    [InlineData(FieldType.Number)]
    [InlineData(FieldType.Files)]
    public void CanChangeType_allows_identity(FieldType type) =>
        Assert.True(FieldTypeCompatibility.CanChangeType(type, type));
}
