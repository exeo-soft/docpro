namespace DocPro.Data.Cataloguing;

/// <summary>
/// Where a <see cref="Document"/> stands with the publishing target (Omeka S).
/// Stored directly on the <c>Documents</c> table via EF Core owned table splitting so every read
/// stays a single-table query with no join.
/// </summary>
public sealed class DocumentSyncStatus
{
    public SyncState State { get; private set; }

    /// <summary>The item's id on the publishing target, once <see cref="State"/> is <see cref="SyncState.Synced"/>.</summary>
    public string? ExternalItemId { get; private set; }

    /// <summary>
    /// Hash of the payload the last successful sync actually sent. Prevents redundant HTTP updates
    /// when a re-publish touches no mapped fields.
    /// </summary>
    public string? LastSyncedPayloadHash { get; private set; }

    public DateTimeOffset? LastSyncedAt { get; private set; }

    /// <summary>Most recent error returned by a direct publish or media ingest attempt, cleared on success.</summary>
    public string? LastError { get; private set; }

    internal void MarkPending() => State = SyncState.Pending;

    internal void MarkFailed(string? errorMessage = null)
    {
        State = SyncState.Failed;
        LastError = Truncate(errorMessage);
    }

    internal void MarkNotPublishable(string? reason = null)
    {
        State = SyncState.NotPublishable;
        LastError = Truncate(reason);
    }

    internal void RecordOutcome(string? externalItemId, SyncState state, string? payloadHash, DateTimeOffset now, string? errorMessage = null)
    {
        ExternalItemId = externalItemId;
        State = state;
        LastSyncedPayloadHash = payloadHash;
        LastSyncedAt = state == SyncState.Synced ? now : null;
        LastError = state == SyncState.Synced ? null : Truncate(errorMessage);
    }

    /// <summary>Values, not the instance: the copy the screen holds must never be the one a context tracks.</summary>
    internal void CopyFrom(DocumentSyncStatus other)
    {
        State = other.State;
        ExternalItemId = other.ExternalItemId;
        LastSyncedPayloadHash = other.LastSyncedPayloadHash;
        LastSyncedAt = other.LastSyncedAt;
        LastError = other.LastError;
    }

    private static string? Truncate(string? text) =>
        text is null || text.Length <= 2000 ? text : text[..2000];
}
