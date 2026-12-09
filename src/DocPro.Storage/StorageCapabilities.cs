namespace DocPro.Storage;

/// <summary>
/// Storage providers are not equivalent (PLAN.md §7.1) — callers check this before calling a
/// capability-gated method on <see cref="IDocumentStorage"/> rather than assuming support.
/// </summary>
/// <param name="CanBrowse">Can list folders/prefixes for the entry-screen import dialog.</param>
/// <param name="CanSignUrl">Can issue a short-lived read URL (SAS / presigned).</param>
/// <param name="CanSideload">Omeka can see the same filesystem directly (no bytes over HTTP).</param>
public readonly record struct StorageCapabilities(bool CanBrowse, bool CanSignUrl, bool CanSideload);
