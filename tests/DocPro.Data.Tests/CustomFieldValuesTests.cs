using System.Text.Json;
using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;

namespace DocPro.Data.Tests;

public sealed class CustomFieldValuesTests
{
    [Fact]
    public void Set_round_trips_every_field_type()
    {
        var values = new CustomFieldValues();

        values.Set(Field("text", FieldType.Text), "Πρακτικό");
        values.Set(Field("count", FieldType.Number), 42m);
        values.Set(Field("signed", FieldType.Date), new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Unspecified));
        values.Set(Field("checked", FieldType.Boolean), value: true);
        values.Set(Field("places", FieldType.MultiSelect), new List<string> { "Αθήνα", "Πάτρα" });

        Assert.Equal("Πρακτικό", values.GetValue(Field("text", FieldType.Text)));
        Assert.Equal(42m, values.GetValue(Field("count", FieldType.Number)));
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Unspecified), values.GetValue(Field("signed", FieldType.Date)));
        Assert.Equal(true, values.GetValue(Field("checked", FieldType.Boolean)));
        Assert.Equal(["Αθήνα", "Πάτρα"], Assert.IsType<List<string>>(values.GetValue(Field("places", FieldType.MultiSelect))), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Set_removes_the_key_for_an_empty_text_value(string? empty)
    {
        var values = new CustomFieldValues();
        values.Set(Field("text", FieldType.Text), "Πρακτικό");

        values.Set(Field("text", FieldType.Text), empty);

        Assert.Equal(0, values.Count);
        Assert.False(values.HasValue("text"));
    }

    [Fact]
    public void Set_removes_the_key_for_an_empty_selection()
    {
        var values = new CustomFieldValues();
        values.Set(Field("places", FieldType.MultiSelect), new List<string> { "Αθήνα" });

        values.Set(Field("places", FieldType.MultiSelect), new List<string>());

        Assert.False(values.HasValue("places"));
    }

    /// <summary>An unticked checkbox is an answer, not an omission — it has to survive the save.</summary>
    [Fact]
    public void Set_keeps_a_checkbox_that_was_deliberately_left_false()
    {
        var values = new CustomFieldValues();

        values.Set(Field("checked", FieldType.Boolean), value: false);

        Assert.True(values.HasValue("checked"));
        Assert.Equal(false, values.GetValue(Field("checked", FieldType.Boolean)));
    }

    [Fact]
    public void HasValue_is_false_for_a_key_that_was_never_set() =>
        Assert.False(new CustomFieldValues().HasValue("nothing"));

    [Fact]
    public void ToFormValues_reads_a_stored_value_through_the_field_that_owns_it()
    {
        var values = CustomFieldValues.Parse("""{"count":"7"}""");

        // Stored as text under an older template, now a Number field: the field decides.
        var asText = values.ToFormValues([Field("count", FieldType.Text)]);
        Assert.Equal("7", asText["count"]);
    }

    /// <summary>
    /// A value catalogued under an older template version stays with the record even though no
    /// field claims it any more (PLAN.md §5.1) — the form shows it as read-only text.
    /// </summary>
    [Fact]
    public void ToFormValues_surfaces_an_orphaned_key_as_text()
    {
        var values = CustomFieldValues.Parse("""{"retired":"παλιά τιμή","alsoRetired":[1,2]}""");

        var formValues = values.ToFormValues([]);

        Assert.Equal("παλιά τιμή", formValues["retired"]);
        Assert.Equal("[1,2]", formValues["alsoRetired"]);
    }

    [Fact]
    public void Set_leaves_a_key_no_field_claims_untouched()
    {
        var values = CustomFieldValues.Parse("""{"retired":"παλιά τιμή"}""");

        values.Set(Field("text", FieldType.Text), "νέα τιμή");

        Assert.True(values.HasValue("retired"));
        Assert.Equal(2, values.Count);
    }

    [Fact]
    public void Parse_of_nothing_is_an_empty_set()
    {
        Assert.Equal(0, CustomFieldValues.Parse(null).Count);
        Assert.Equal(0, CustomFieldValues.Parse("").Count);
    }

    [Fact]
    public void ToJson_round_trips_through_Parse()
    {
        var values = new CustomFieldValues();
        values.Set(Field("text", FieldType.Text), "Πρακτικό");
        values.Set(Field("count", FieldType.Number), 42m);

        var reread = CustomFieldValues.Parse(values.ToJson());

        Assert.True(values.ValueEquals(reread));
        Assert.Equal("Πρακτικό", reread.GetValue(Field("text", FieldType.Text)));
    }

    /// <summary>
    /// The clone is what the clipboard and the save snapshot hand around, so an edit after the copy
    /// must not reach back into it.
    /// </summary>
    [Fact]
    public void Clone_does_not_share_state_with_the_original()
    {
        var values = new CustomFieldValues();
        values.Set(Field("text", FieldType.Text), "πρώτη");

        var copy = values.Clone();
        values.Set(Field("text", FieldType.Text), "δεύτερη");

        Assert.Equal("πρώτη", copy.GetValue(Field("text", FieldType.Text)));
        Assert.False(values.ValueEquals(copy));
    }

    /// <summary>
    /// What EF's change tracking rests on: without it every save would either write the column
    /// every time or never notice it changed.
    /// </summary>
    [Fact]
    public void ValueEquals_compares_content_not_identity()
    {
        var one = new CustomFieldValues();
        one.Set(Field("text", FieldType.Text), "ίδια");
        var other = new CustomFieldValues();
        other.Set(Field("text", FieldType.Text), "ίδια");

        Assert.True(one.ValueEquals(other));
        Assert.False(one.ValueEquals(other: null));
    }

    [Fact]
    public void Raw_exposes_the_stored_json_without_letting_it_be_edited()
    {
        var values = new CustomFieldValues();
        values.Set(Field("count", FieldType.Number), 42m);

        Assert.Equal(JsonValueKind.Number, values.Raw["count"].ValueKind);
    }

    private static CustomFieldSpec Field(string key, FieldType fieldType) =>
        new() { Key = key, LabelEl = key, FieldType = fieldType };
}
