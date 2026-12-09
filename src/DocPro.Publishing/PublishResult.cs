namespace DocPro.Publishing;

public sealed record PublishResult(bool Success, string? ExternalItemId, string? ErrorMessage, IReadOnlyList<string> Warnings);
