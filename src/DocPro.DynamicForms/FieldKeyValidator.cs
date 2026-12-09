using System.Text.RegularExpressions;

namespace DocPro.DynamicForms;

/// <summary>Validates the shape of a <see cref="FieldDefinition.Key"/> (e.g. "topos_ekdosis").</summary>
public static partial class FieldKeyValidator
{
    public static bool IsValid(string key) => !string.IsNullOrEmpty(key) && KeyPattern().IsMatch(key);

    // No nested quantifiers, so no catastrophic-backtracking risk; source-generated at compile time.
#pragma warning disable MA0009
    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex KeyPattern();
#pragma warning restore MA0009
}
