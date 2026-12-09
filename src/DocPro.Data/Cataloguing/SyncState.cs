namespace DocPro.Data.Cataloguing;

/// <summary>Whether a <see cref="Document"/> has reached the publishing target.</summary>
public enum SyncState
{
    NotSynced,
    Pending,
    Synced,
    Failed,

    /// <summary>
    /// Pinned to a local template version that was never imported from the target,
    /// so the worker will not send it. The record is fine — it just predates the target's schema.
    /// </summary>
    NotPublishable,
}
