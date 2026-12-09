using System.Collections.Concurrent;

namespace DocPro.Web.Services;

/// <summary>
/// Holds the most recently copied record per user and project, so Copy on one record and Paste on
/// another survive the page reload that the entry screen does between records (Save &amp; New
/// navigates). Per project because a record's classification and fields only exist in its own
/// project (spec §5.6). A singleton and not circuit state for the same reason as before; one entry
/// per user and project, overwritten by the next Copy. Lost on restart, which is what a clipboard
/// should do.
/// </summary>
public sealed class DocumentClipboard
{
    private readonly ConcurrentDictionary<(string UserName, int ProjectId), DocumentClipboardEntry> _entries = new();

    public void Set(string userName, int projectId, DocumentClipboardEntry entry) => _entries[(userName, projectId)] = entry;

    /// <summary>What this user last copied in this project, or <see langword="null"/> — including for an unauthenticated caller.</summary>
    public DocumentClipboardEntry? Get(string? userName, int projectId) =>
        userName is not null && _entries.TryGetValue((userName, projectId), out var entry) ? entry : null;
}
