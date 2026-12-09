namespace DocPro.Publishing;

/// <summary>Everything needed to build one document's publishing payload (PLAN.md §6.4 step 6).</summary>
/// <param name="ResourceTemplateExternalId">
/// The target-side record shape the document's pinned template version was imported from, so the
/// published item is tagged with it (PLAN.md §6.5). Null leaves the item untemplated.
/// </param>
public sealed record DocumentPublishingSnapshot(
    string Title,
    IReadOnlyList<string> ItemSetExternalIds,
    IReadOnlyList<DocumentPublishingFieldValue> FieldValues,
    string? ResourceTemplateExternalId = null);
