namespace DocPro.DynamicForms;

/// <summary>The editor a <see cref="FieldDefinition"/> renders as (PLAN.md §4.1).</summary>
public enum FieldType
{
    Text,
    MultilineText,
    Number,
    Date,
    Boolean,
    SingleSelect,
    MultiSelect,
    Files,
}
