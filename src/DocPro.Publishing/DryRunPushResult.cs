namespace DocPro.Publishing;

public sealed record DryRunPushResult(bool Success, string? ErrorMessage, IReadOnlyList<string> Warnings);
