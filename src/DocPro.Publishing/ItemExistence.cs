namespace DocPro.Publishing;

/// <summary>
/// Whether an item we previously published is still there (PLAN.md §10 Phase 4 — reconciliation).
/// Deliberately three-state: an unreachable target must never be read as "deleted", or one network
/// outage would re-publish the entire catalogue.
/// </summary>
public enum ItemExistence
{
    /// <summary>The target answered and the item is there.</summary>
    Exists,

    /// <summary>The target answered and the item is gone — safe to act on.</summary>
    Missing,

    /// <summary>No usable answer (unreachable, timeout, unexpected status). Change nothing.</summary>
    Unknown,
}
