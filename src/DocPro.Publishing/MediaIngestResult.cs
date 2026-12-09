namespace DocPro.Publishing;

/// <summary>
/// Per-file outcomes, because media ingest partially succeeds all the time — one corrupt scan in a
/// 300-page book must not re-upload the other 299 on the next attempt. <see cref="FatalError"/> is
/// the other shape of failure: the batch was abandoned part-way (an unreachable target, say), so
/// <see cref="Results"/> still holds whatever completed first but says nothing about the rest.
/// </summary>
public sealed record MediaIngestResult(IReadOnlyList<MediaIngestItemResult> Results, string? FatalError = null);
