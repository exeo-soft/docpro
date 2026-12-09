namespace DocPro.Storage;

/// <summary>Returned by <see cref="IDocumentStorage.SaveAsync"/>. Feeds DocumentFile.SizeBytes/Checksum (PLAN.md §4.2).</summary>
public sealed record StorageEntryMetadata(long SizeBytes, string Sha256Checksum);
