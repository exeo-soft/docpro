namespace DocPro.Publishing;

public sealed record DryRunPreviewResult(string PayloadJson, IReadOnlyList<string> Warnings);
