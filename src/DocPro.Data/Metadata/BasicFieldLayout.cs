using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// How one of the entry screen's built-in fields is laid out. These fields are part of the record
/// itself — <see cref="Cataloguing.Document.Title"/> and friends are columns, not template JSON —
/// so unlike a <see cref="FieldDefinition"/> there is nothing here to add or delete: the admin can
/// only decide where each one sits, how wide it is, and whether it is offered at all.
/// </summary>
public sealed class BasicFieldLayout
{
    /// <summary>One of the <see cref="BasicFieldCatalog"/> keys. Settable so this round-trips
    /// through JSON; nothing ever changes it on an existing entry.</summary>
    public required string Key { get; set; }

    public int DisplayOrder { get; set; }

    /// <summary>Columns of the four-column row, as with <see cref="FieldDefinition.ColumnSpan"/>.</summary>
    public int ColumnSpan { get; set; } = FieldDefinition.DefaultColumnSpan;

    /// <summary>Always true for the fields <see cref="BasicFieldCatalog.CanHide"/> refuses to hide.</summary>
    public bool IsVisible { get; set; } = true;
}
