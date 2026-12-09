namespace DocPro.Data.Storage;

/// <summary>What the viewer endpoint serves.</summary>
public sealed record DocumentFileContent(Stream Content, string ContentType, bool FromPublishingTarget);
