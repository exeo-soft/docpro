namespace DocPro.DynamicForms;

/// <summary>
/// One reason a form is not complete, in the terms the form is written in: which field, and what
/// is wrong with it.
/// <para>
/// The key, not a label. Whoever displays this has the schema and the resources to turn a key into
/// the words the operator reads, and — on the entry screen — into the anchor that scrolls to the
/// field. A pre-formatted sentence would be usable by none of them.
/// </para>
/// </summary>
public sealed record FieldViolation(string FieldKey, FieldViolationKind Kind);
