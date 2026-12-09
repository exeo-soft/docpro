namespace DocPro.Data.Cataloguing;

/// <summary>One page/scan attached to a <see cref="Document"/>, in display order (PLAN.md §4.2/D11).</summary>
public class DocumentFile
{
    public int Id { get; init; }

    public int DocumentId { get; set; }

    public int SortOrder { get; set; }

    /// <summary>The <c>InstanceSetting</c> "Storage:Provider" value active when this file was stored — providers can change later, existing files must still know where they live.</summary>
    public required string StorageProvider { get; set; }

    public required string RelativePath { get; set; }

    public required string FileName { get; set; }

    public required string MimeType { get; set; }

    public long SizeBytes { get; set; }

    public string? Checksum { get; set; }

    public string? ExternalMediaId { get; set; }

    public IngestState IngestState { get; set; }

    /// <summary>
    /// Set when the record holding this scan is soft-deleted (concurrent-save spec §4.3). The file
    /// row stays behind — nothing is ever really deleted (PLAN.md §4.3) — but a released scan drops
    /// out of <c>IX_DocumentFiles_ProjectId_RelativePathHash</c>'s filter, so its path can be
    /// attached to another record again.
    /// </summary>
    public bool IsReleased { get; set; }
}
