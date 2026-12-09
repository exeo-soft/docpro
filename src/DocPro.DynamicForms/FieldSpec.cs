namespace DocPro.DynamicForms;

/// <summary>
/// One field of a filled-in form, as everything other than the editor needs to see it: a key, a
/// place on the page, whether it has to be filled in, and what constrains its value.
/// <para>
/// The point of the abstraction is that a field the host renders itself — a column of its own
/// record — and a field an admin defined in a template are the same thing here. One pass over
/// <see cref="FormSchema.AllFields"/> validates both, which is the difference between one rule and
/// two copies of it that drift apart.
/// </para>
/// </summary>
public abstract record FieldSpec
{
    public required string Key { get; init; }

    public bool IsRequired { get; init; }

    public int DisplayOrder { get; init; }

    public int ColumnSpan { get; init; } = FieldDefinition.DefaultColumnSpan;

    public FieldRules Rules { get; init; } = FieldRules.None;

    /// <summary>
    /// Whether the operator is actually given a chance to fill this in. A field that is not
    /// offered is never a violation: asking for something the screen does not show would leave the
    /// record permanently unpublishable with nothing to click.
    /// </summary>
    public abstract bool IsOffered { get; }
}
