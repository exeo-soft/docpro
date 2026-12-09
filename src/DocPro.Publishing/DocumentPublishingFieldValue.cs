namespace DocPro.Publishing;

/// <summary>
/// One mapped field's value(s) for a dry-run/publish payload. <see cref="ValueType"/> is a plain
/// string (<c>PublishingValueType.ToString()</c>) rather than the <c>DocPro.DynamicForms</c> enum
/// — carrying that enum across would create a new cross-engine dependency (PLAN.md §3.2).
/// </summary>
public sealed record DocumentPublishingFieldValue(
    string TargetTerm,
    string TargetPropertyId,
    string ValueType,
    string? CustomVocabId,
    string? Language,
    bool JoinMultipleValues,
    IReadOnlyList<string> Values);
