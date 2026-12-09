namespace DocPro.Publishing;

/// <summary>
/// One file to attach to an already-published item (PLAN.md §7.2). <see cref="CorrelationKey"/> is
/// an opaque string the caller parses back to its own row, so the engine never learns about
/// <c>DocumentFile</c>.
/// <para>
/// The properties below <see cref="Mode"/> are mode-specific rather than universally required,
/// which is why they are init-only instead of positional: only <see cref="OpenReadAsync"/> matters
/// for <see cref="MediaIngestMode.Multipart"/>, only <see cref="SideloadFileName"/> for
/// <see cref="MediaIngestMode.Sideload"/>, only <see cref="GetSignedUrlAsync"/> for
/// <see cref="MediaIngestMode.SignedUrl"/>. An implementation validates what it needs and fails
/// that one file rather than the batch.
/// </para>
/// </summary>
public sealed record DocumentMediaSnapshot(
    string CorrelationKey,
    string FileName,
    string MimeType,
    MediaIngestMode Mode)
{
    public long SizeBytes { get; init; }

    /// <summary>Path relative to the sideload directory the target is configured with.</summary>
    public string? SideloadFileName { get; init; }

    /// <summary>
    /// Issues a short-lived read-only URL. A delegate, not a string, so the token is minted per file
    /// at the moment of ingest rather than up front for the whole batch (PLAN.md §7.2) — 300 pages
    /// behind a slow queue would otherwise start expiring before their turn came.
    /// </summary>
    public Func<CancellationToken, Task<string>>? GetSignedUrlAsync { get; init; }

    /// <summary>
    /// Opens the file's bytes. A delegate rather than a <c>Stream</c> so nothing is opened for a
    /// file the target ends up rejecting, and so the engine needs no <c>IDocumentStorage</c> here.
    /// </summary>
    public Func<CancellationToken, Task<Stream>>? OpenReadAsync { get; init; }
}
