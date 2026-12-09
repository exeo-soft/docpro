namespace DocPro.Data.Cataloguing;

/// <summary>
/// Whether a <see cref="DocumentFile"/> has reached the publishing target. Only a
/// schema placeholder in Phase 3 — the outbox worker that actually drives this is Phase 4.
/// </summary>
public enum IngestState
{
    NotIngested,
    Ingested,
    Failed,
}
