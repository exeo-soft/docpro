namespace DocPro.Publishing.OmekaS;

/// <summary>
/// For when the Omeka server has the same NAS mounted that we write to (PLAN.md §7.2), via the
/// <c>FileSideload</c> module: Omeka reads the file off disk itself and zero bytes cross HTTP.
/// The path is relative to the <c>sideload_dir</c> configured on the Omeka side — a deployment
/// fact this code cannot check, so a wrong mount surfaces here as a plain per-file failure.
/// </summary>
internal sealed class OmekaSideloadMediaIngester(OmekaApiClient apiClient, OmekaConnectionSettings connection) : IOmekaMediaIngester
{
    public async Task<MediaIngestItemResult> IngestAsync(int itemId, DocumentMediaSnapshot media, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(media.SideloadFileName))
            return OmekaMediaPayload.Failure(media, "Δεν δόθηκε διαδρομή sideload για το αρχείο.");

        var body = OmekaMediaPayload.BuildBody(itemId, media, "sideload");
        body["ingest_filename"] = media.SideloadFileName;

        using var response = await apiClient.PostAsync(connection, OmekaMediaPayload.Path, body, cancellationToken);
        return await OmekaMediaPayload.ReadResultAsync(response, media, cancellationToken);
    }
}
