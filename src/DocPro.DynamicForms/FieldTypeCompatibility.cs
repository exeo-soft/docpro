namespace DocPro.DynamicForms;

/// <summary>
/// Only safe widenings are allowed when an admin changes a field's type on an existing template
/// (PLAN.md §5.2/§5.3) — anything that could make old values unparsable (e.g. Text → Number,
/// where "περίπου 1850" would break) is rejected.
/// </summary>
public static class FieldTypeCompatibility
{
    private static readonly Dictionary<FieldType, FieldType[]> SafeWidenings = new()
    {
        [FieldType.Text] = [FieldType.MultilineText],
        [FieldType.SingleSelect] = [FieldType.MultiSelect],
    };

    public static bool CanChangeType(FieldType from, FieldType to) =>
        from == to || (SafeWidenings.TryGetValue(from, out var allowed) && Array.IndexOf(allowed, to) >= 0);
}
