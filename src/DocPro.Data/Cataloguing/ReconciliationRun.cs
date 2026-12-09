namespace DocPro.Data.Cataloguing;

/// <summary>
/// One pass of nightly reconciliation. Deliberately a record of what was found and
/// nothing more — the plan is explicit that reconciliation is a read-only report with «καμία
/// αυτόματη διόρθωση». Acting on drift is an administrator's decision, taken from <c>/admin/sync</c>.
/// </summary>
public class ReconciliationRun
{
    public int Id { get; init; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Null while a run is in flight, so a crashed run stays visibly unfinished instead of looking like a clean result.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>The user who pressed «Έλεγχος τώρα», or null for the nightly run.</summary>
    public string? TriggeredBy { get; set; }

    public int CheckedCount { get; set; }

    /// <summary>Records the target confirmed are gone.</summary>
    public int MissingCount { get; set; }

    /// <summary>Records the target gave no usable answer for — see <c>ItemExistence.Unknown</c>. Counted apart from Missing precisely so nobody reads an outage as a mass deletion.</summary>
    public int UnknownCount { get; set; }

    /// <summary>
    /// Where the next run resumes. A full catalogue can be far more than one night's worth of
    /// HTTP calls, so each run walks a capped window and leaves a cursor; zero means "start over".
    /// </summary>
    public int LastCheckedDocumentId { get; set; }

    /// <summary>Human-readable lines, one per finding. Null when nothing drifted.</summary>
    public string? Findings { get; set; }
}
