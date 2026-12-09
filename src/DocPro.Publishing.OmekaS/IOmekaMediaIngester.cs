namespace DocPro.Publishing.OmekaS;

/// <summary>
/// One of the three ways Omeka can be given a file (PLAN.md §7.2). Each adapter handles exactly one
/// file per call — <c>POST api/media</c> against an item that already exists, never <c>PUT</c> on the
/// item itself (§11 pitfall 7) — so one bad scan fails alone instead of taking the batch with it.
/// <para>
/// Network failures are deliberately allowed to propagate: <see cref="OmekaSPublishingTarget"/>
/// already classifies those, and repeating that logic per adapter is how the classification drifts.
/// </para>
/// </summary>
internal interface IOmekaMediaIngester
{
    Task<MediaIngestItemResult> IngestAsync(int itemId, DocumentMediaSnapshot media, CancellationToken cancellationToken);
}
