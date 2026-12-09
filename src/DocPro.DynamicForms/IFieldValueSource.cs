namespace DocPro.DynamicForms;

/// <summary>
/// Whatever holds the values of a filled-in form. Implemented by the host's own record type, which
/// is what lets <see cref="FormSchema.Validate"/> read a built-in field and an admin-defined one
/// through the same call without the engine ever learning what a "Title" is.
/// </summary>
public interface IFieldValueSource
{
    /// <summary>
    /// Whether the field counts as filled in. Not the same as "a value is present": an empty
    /// string and an empty multi-select are absent, while <c>false</c> in a checkbox is an answer
    /// the operator gave.
    /// </summary>
    bool HasValue(string fieldKey);

    /// <summary>
    /// The value itself, for the rules that look at it rather than at whether it is there. Null
    /// both for a field with no value and for a key the source does not know.
    /// </summary>
    object? GetValue(string fieldKey);
}
