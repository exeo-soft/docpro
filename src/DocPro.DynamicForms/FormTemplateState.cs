namespace DocPro.DynamicForms;

/// <summary>
/// A <see cref="FormTemplate"/> is either the one being edited (Draft) or an immutable,
/// already-live snapshot (Published) — see PLAN.md §5.3 versioning.
/// </summary>
public enum FormTemplateState
{
    Draft,
    Published,
}
