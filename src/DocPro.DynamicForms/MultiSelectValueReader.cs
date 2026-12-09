namespace DocPro.DynamicForms;

/// <summary>
/// A field promoted from SingleSelect to MultiSelect (PLAN.md §5.3) leaves old records holding a
/// single string where new ones hold an array — this reader accepts both, with no one-off
/// migration ever needed.
/// </summary>
public static class MultiSelectValueReader
{
    public static IReadOnlyList<string> ReadValues(object? raw) => raw switch
    {
        null => [],
        string single => [single],
        IEnumerable<string> many => [.. many],
        _ => [raw.ToString() ?? string.Empty],
    };
}
