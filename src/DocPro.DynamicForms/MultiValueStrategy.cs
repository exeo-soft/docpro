namespace DocPro.DynamicForms;

/// <summary>How a <see cref="FieldType.MultiSelect"/> field's selected values become property values on the publishing target.</summary>
public enum MultiValueStrategy
{
    /// <summary>Each selected term becomes its own value entry.</summary>
    SeparateValues,

    /// <summary>All selected terms are concatenated into a single value.</summary>
    Joined,
}
