using DocPro.Data.Cataloguing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Result of publishing a document directly to the configured publishing target (Omeka S).
/// </summary>
public sealed record DocumentPublishOutcome(
    bool TargetConfigured,
    bool Success,
    SyncState SyncState,
    string? ExternalItemId,
    string? ErrorMessage)
{
    public static DocumentPublishOutcome NotConfigured() =>
        new(TargetConfigured: false, Success: true, SyncState.NotSynced, ExternalItemId: null, ErrorMessage: null);

    public static DocumentPublishOutcome NotPublishable(string reason) =>
        new(TargetConfigured: true, Success: false, SyncState.NotPublishable, ExternalItemId: null, ErrorMessage: reason);

    public static DocumentPublishOutcome Succeeded(string? externalItemId, string? mediaWarning = null) =>
        new(TargetConfigured: true, Success: mediaWarning is null, SyncState.Synced, externalItemId, mediaWarning);

    public static DocumentPublishOutcome Failed(string? externalItemId, string errorMessage) =>
        new(TargetConfigured: true, Success: false, SyncState.Failed, externalItemId, errorMessage);
}
