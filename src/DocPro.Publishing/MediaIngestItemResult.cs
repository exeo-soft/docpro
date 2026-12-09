namespace DocPro.Publishing;

/// <summary>The outcome for one file. Keyed by the <c>CorrelationKey</c> it was requested with.</summary>
public sealed record MediaIngestItemResult(
    string CorrelationKey,
    bool Success,
    string? ExternalMediaId,
    string? ErrorMessage);
