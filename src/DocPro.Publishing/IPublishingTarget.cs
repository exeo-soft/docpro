namespace DocPro.Publishing;

/// <summary>
/// The one abstraction the rest of the app depends on for publishing (PLAN.md §6.1) — the word
/// "Omeka" never appears outside <c>DocPro.Publishing.OmekaS</c>. Publishing is an optional
/// capability (D7); <see cref="PublishingState.Disabled"/> means no target at all.
/// </summary>
public interface IPublishingTarget
{
    Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>The live property list for field mapping (PLAN.md §6.4 step 5) — empty on any failure, never throws.</summary>
    Task<IReadOnlyList<PublishingPropertyOption>> ListPropertiesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The item sets the target already has, for linking a Category or SubCategory to one that
    /// exists rather than creating a duplicate. Flat by design — see
    /// <see cref="PublishingItemSetOption"/>. Empty on any failure, never throws.
    /// </summary>
    Task<IReadOnlyList<PublishingItemSetOption>> ListItemSetsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The controlled term lists the target already has, with their values, for binding a
    /// SingleSelect/MultiSelect field to one. Empty on any failure, never throws.
    /// </summary>
    Task<IReadOnlyList<PublishingVocabularyOption>> ListVocabulariesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The record shapes the target defines, with the properties each declares — the target's own
    /// notion of "document type". Empty on any failure, never throws.
    /// </summary>
    Task<IReadOnlyList<PublishingTemplateOption>> ListResourceTemplatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the whole schema for import (PLAN.md §6.5) — item sets, vocabularies and templates in
    /// one go. Unlike the <c>List*</c> methods above this is all-or-nothing: a failure on any page
    /// fails the whole read, because the import retires whatever is not listed and a short list
    /// would retire things that still exist. Never throws.
    /// </summary>
    Task<PublishingSchemaReadResult> ReadSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>Builds the JSON payload a real publish would send, without sending it (PLAN.md §6.4 step 6). Never throws — resolution failures show up as <see cref="DryRunPreviewResult.Warnings"/>.</summary>
    Task<DryRunPreviewResult> BuildDryRunPreviewAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>Actually creates the item (private) and deletes it immediately after — proves the mapping produces something Omeka accepts, before the outbox worker exists.</summary>
    Task<DryRunPushResult> TestPushAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>The real push (PLAN.md §6.6) — called only by the outbox worker, never inline with the "Δημοσίευση" button.</summary>
    Task<PublishResult> PublishAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-pushes an already-published record after a local edit. Returns the external id again so
    /// the caller can treat update and create identically; an implementation is free to replace the
    /// item and hand back a different id.
    /// </summary>
    Task<PublishResult> UpdateAsync(string externalItemId, DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default);

    Task<UnpublishResult> UnpublishAsync(string externalItemId, CancellationToken cancellationToken = default);

    /// <summary>Does the item we think we published still exist? Used by nightly reconciliation — see <see cref="ItemExistence.Unknown"/>, which must be treated as "leave it alone".</summary>
    Task<ItemExistenceResult> ItemExistsAsync(string externalItemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attaches files to an item that already exists (PLAN.md §7.2). Separate from
    /// <see cref="PublishAsync"/> and <see cref="UpdateAsync"/> on purpose: those send metadata,
    /// and a metadata update must never be the thing that drags megabytes across the network —
    /// nor is it allowed to touch the media list at all (PLAN.md §11 pitfall 7). Never throws;
    /// failures come back per file so a retry only re-sends what actually failed.
    /// </summary>
    Task<MediaIngestResult> IngestMediaAsync(
        string externalItemId,
        IReadOnlyList<DocumentMediaSnapshot> media,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads back, exactly as uploaded, a file <see cref="IngestMediaAsync"/> sent — the fallback
    /// when the storage source cannot serve the original. Null on any failure, never throws.
    /// </summary>
    Task<MediaDownload?> DownloadMediaAsync(
        string externalMediaId,
        CancellationToken cancellationToken = default);
}
