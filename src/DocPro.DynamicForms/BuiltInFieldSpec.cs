namespace DocPro.DynamicForms;

/// <summary>
/// A field the host renders itself, because it is a column of the host's own record rather than
/// template data. The engine knows nothing about what it means and never draws it — it only needs
/// to know that it exists, whether it is required, and whether the admin has left it on screen, so
/// that one validation pass covers it alongside the admin-defined fields.
/// <para>
/// Carries no label: the host's built-in fields are named by its own resources, and a translated
/// string has no business being pinned into a schema.
/// </para>
/// </summary>
public sealed record BuiltInFieldSpec : FieldSpec
{
    /// <summary>Whether the admin has left the field on the entry screen.</summary>
    public bool IsVisible { get; init; } = true;

    public override bool IsOffered => IsVisible;
}
