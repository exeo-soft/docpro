namespace DocPro.DynamicForms;

/// <summary>
/// The <c>id</c> a rendered dynamic field carries, so a validation summary elsewhere on the page
/// can link to it. One place rather than two string literals that have to stay in step.
/// </summary>
public static class FieldAnchorId
{
    /// <summary>
    /// Prefixed because a <see cref="FieldDefinition.Key"/> is only unique among fields, and the
    /// page it lands on has ids of its own. The key itself is already id-safe — see
    /// <see cref="FieldKeyValidator"/>.
    /// </summary>
    public static string For(string fieldKey) => $"field-{fieldKey}";
}
