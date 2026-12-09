namespace DocPro.DynamicForms.Tests;

public sealed class FormSchemaTests
{
    [Fact]
    public void AllFields_puts_the_built_in_fields_first_each_group_in_display_order()
    {
        var schema = new FormSchema(
            templateVersionId: 7,
            builtInFields: [BuiltIn("Category", order: 1), BuiltIn("Title", order: 0)],
            customFields: [Custom("notes", order: 1), Custom("shelf", order: 0)]);

        Assert.Equal(["Title", "Category", "shelf", "notes"], schema.AllFields.Select(f => f.Key), StringComparer.Ordinal);
    }

    [Fact]
    public void VisibleBuiltInFields_leaves_out_what_the_admin_hid()
    {
        var schema = new FormSchema(7, [BuiltIn("Title"), BuiltIn("Language", isVisible: false)], []);

        Assert.Equal(["Title"], schema.VisibleBuiltInFields.Select(f => f.Key), StringComparer.Ordinal);
        Assert.Equal(2, schema.BuiltInFields.Count);
    }

    [Fact]
    public void FindCustomField_does_not_answer_for_a_built_in_key()
    {
        var schema = new FormSchema(7, [BuiltIn("Title")], [Custom("shelf")]);

        Assert.Null(schema.FindCustomField("Title"));
        Assert.NotNull(schema.FindCustomField("shelf"));
    }

    [Fact]
    public void Validate_reports_every_required_field_left_empty_in_the_order_they_appear()
    {
        var schema = new FormSchema(
            7,
            [BuiltIn("Title", order: 0, isRequired: true), BuiltIn("Language", order: 1)],
            [Custom("shelf", order: 0, isRequired: true), Custom("notes", order: 1, isRequired: true)]);

        var violations = schema.Validate(new StubValues("notes"));

        Assert.Equal(["Title", "shelf"], violations.Select(v => v.FieldKey), StringComparer.Ordinal);
        Assert.All(violations, v => Assert.Equal(FieldViolationKind.Required, v.Kind));
    }

    /// <summary>
    /// A deprecated field is read-only on the form, so requiring it would ask for something the
    /// operator has no way to give.
    /// </summary>
    [Fact]
    public void Validate_skips_a_required_field_that_has_been_deprecated()
    {
        var schema = new FormSchema(7, [], [Custom("shelf", isRequired: true, isDeprecated: true)]);

        Assert.Empty(schema.Validate(new StubValues()));
    }

    [Fact]
    public void Validate_skips_a_built_in_field_the_admin_hid()
    {
        var schema = new FormSchema(7, [BuiltIn("Language", isRequired: true, isVisible: false)], []);

        Assert.Empty(schema.Validate(new StubValues()));
    }

    [Fact]
    public void FindField_answers_for_built_in_and_admin_defined_keys_alike()
    {
        var schema = new FormSchema(7, [BuiltIn("Title")], [Custom("shelf")]);

        Assert.IsType<BuiltInFieldSpec>(schema.FindField("Title"));
        Assert.IsType<CustomFieldSpec>(schema.FindField("shelf"));
        Assert.Null(schema.FindField("retired"));
    }

    [Fact]
    public void Validate_reports_a_value_longer_than_maxLength()
    {
        var schema = SchemaWith(Rules(maxLength: 5));

        Assert.Equal([FieldViolationKind.TooLong], Kinds(schema, "έξι!!!"));
        Assert.Empty(schema.Validate(Values("shelf", "πέντε")));
    }

    [Fact]
    public void Validate_reports_a_number_outside_its_bounds()
    {
        var schema = SchemaWith(Rules(minimum: 1900, maximum: 2100));

        Assert.Equal([FieldViolationKind.BelowMinimum], Kinds(schema, 1899m));
        Assert.Equal([FieldViolationKind.AboveMaximum], Kinds(schema, 2101m));
        Assert.Empty(schema.Validate(Values("shelf", 2026m)));
    }

    [Fact]
    public void Validate_reports_a_value_that_does_not_match_its_pattern()
    {
        var schema = SchemaWith(Rules(pattern: "^[0-9]{4}$"));

        Assert.Equal([FieldViolationKind.PatternMismatch], Kinds(schema, "ΑΒΓ"));
        Assert.Empty(schema.Validate(Values("shelf", "2026")));
    }

    /// <summary>One value can break two rules, and the operator needs to be told both.</summary>
    [Fact]
    public void Validate_reports_every_rule_one_value_breaks()
    {
        var schema = SchemaWith(Rules(maxLength: 3, pattern: "^[0-9]+$"));

        Assert.Equal([FieldViolationKind.TooLong, FieldViolationKind.PatternMismatch], Kinds(schema, "ΑΒΓΔ"));
    }

    /// <summary>
    /// A blank optional field failing a pattern is the classic way to make a form impossible to
    /// finish — and there is nothing there to be too long or out of range either.
    /// </summary>
    [Fact]
    public void Validate_holds_an_empty_field_to_no_rule_but_required()
    {
        var schema = SchemaWith(Rules(maxLength: 3, minimum: 10, pattern: "^[0-9]+$"));

        Assert.Empty(schema.Validate(new StubValues()));
    }

    /// <summary>
    /// A rule written for a shape the field no longer has says nothing, rather than refusing every
    /// value: the admin changed the field's type and left its validation behind, which is a
    /// mistake to notice on the admin screen and not one to make the record unpublishable for.
    /// </summary>
    [Fact]
    public void Validate_ignores_a_rule_aimed_at_the_wrong_shape()
    {
        Assert.Empty(SchemaWith(Rules(minimum: 10)).Validate(Values("shelf", "κείμενο")));
        Assert.Empty(SchemaWith(Rules(maxLength: 2)).Validate(Values("shelf", 123456m)));
        Assert.Empty(SchemaWith(Rules(pattern: "^[0-9]+$")).Validate(Values("shelf", value: true)));
    }

    [Fact]
    public void Validate_reports_a_required_field_before_the_rules_of_the_ones_that_are_filled_in()
    {
        var schema = new FormSchema(
            7,
            [BuiltIn("Title", order: 0, isRequired: true)],
            [Custom("shelf", order: 0) with { Rules = Rules(maxLength: 2) }]);

        var violations = schema.Validate(Values("shelf", "πολύ μεγάλο"));

        Assert.Equal(["Title", "shelf"], violations.Select(v => v.FieldKey), StringComparer.Ordinal);
        Assert.Equal([FieldViolationKind.Required, FieldViolationKind.TooLong], violations.Select(v => v.Kind));
    }

    private static FormSchema SchemaWith(FieldRules rules) =>
        new(7, [], [Custom("shelf") with { Rules = rules }]);

    private static FieldRules Rules(int? maxLength = null, decimal? minimum = null, decimal? maximum = null, string? pattern = null) =>
        new() { MaxLength = maxLength, Minimum = minimum, Maximum = maximum, Pattern = pattern };

    private static IReadOnlyList<FieldViolationKind> Kinds(FormSchema schema, object value) =>
        [.. schema.Validate(Values("shelf", value)).Select(v => v.Kind)];

    private static StubValue Values(string key, object value) => new(key, value);

    private static BuiltInFieldSpec BuiltIn(string key, int order = 0, bool isRequired = false, bool isVisible = true) =>
        new() { Key = key, DisplayOrder = order, IsRequired = isRequired, IsVisible = isVisible };

    private static CustomFieldSpec Custom(string key, int order = 0, bool isRequired = false, bool isDeprecated = false) =>
        new() { Key = key, LabelEl = key, DisplayOrder = order, IsRequired = isRequired, IsDeprecated = isDeprecated };

    /// <summary>Answers "filled in" for the keys it was handed and nothing else.</summary>
    private sealed class StubValues(params string[] filledKeys) : IFieldValueSource
    {
        public bool HasValue(string fieldKey) => filledKeys.Contains(fieldKey, StringComparer.Ordinal);

        public object? GetValue(string fieldKey) => HasValue(fieldKey) ? fieldKey : null;
    }

    /// <summary>One key holding one real value — what the rule checks actually read.</summary>
    private sealed class StubValue(string key, object value) : IFieldValueSource
    {
        public bool HasValue(string fieldKey) => string.Equals(fieldKey, key, StringComparison.Ordinal);

        public object? GetValue(string fieldKey) => HasValue(fieldKey) ? value : null;
    }
}
