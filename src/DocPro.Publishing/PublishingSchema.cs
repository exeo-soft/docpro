namespace DocPro.Publishing;

/// <summary>
/// Everything the publishing target defines that DocPro imports as its own schema (PLAN.md §6.5):
/// the item sets that become categories, the term lists that become vocabularies and the record
/// shapes that become document types with their forms.
/// </summary>
/// <remarks>
/// Only ever produced complete. An import retires every local row the target no longer lists, so a
/// schema missing a page would retire things that still exist — see
/// <see cref="IPublishingTarget.ReadSchemaAsync"/>.
/// </remarks>
public sealed record PublishingSchema(
    IReadOnlyList<PublishingItemSetOption> ItemSets,
    IReadOnlyList<PublishingVocabularyOption> Vocabularies,
    IReadOnlyList<PublishingTemplateOption> Templates);
