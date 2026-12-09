namespace DocPro.Storage;

/// <summary>
/// One row in a <see cref="IDocumentStorage.BrowseAsync"/> result. For object storage, "folder"
/// means a virtual prefix, not a real directory (PLAN.md §7.1) — callers don't need to care.
/// </summary>
/// <param name="SizeBytes">
/// File size when the provider's listing already carries it, which both current providers' do;
/// always <c>null</c> for a folder. Never worth a second round trip, so a provider that would
/// have to stat each entry separately leaves it null and the caller treats it as unknown.
/// </param>
public sealed record StorageBrowseEntry(string Name, string RelativePath, bool IsFolder, long? SizeBytes = null);
