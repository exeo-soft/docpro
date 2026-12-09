using DocPro.Data.Cataloguing;

namespace DocPro.Data.Publishing;

/// <summary>One row of the «Αποτυχημένοι συγχρονισμοί» list.</summary>
public sealed record FailedSyncSummary(
    int DocumentId,
    string DocumentTitle,
    SyncState SyncState,
    string? LastError,
    DateTimeOffset ModifiedAt);
