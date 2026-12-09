namespace DocPro.Publishing.OmekaS;

/// <summary>
/// The cloud equivalent of sideload (PLAN.md §7.2): Omeka downloads the file straight from blob/S3
/// through a short-lived read-only URL, so the bytes never pass through the app. Requires the Omeka
/// server to have outbound access to the storage host — checked once at connection-test time (§6.3),
/// not per file.
/// </summary>
internal sealed class OmekaSignedUrlMediaIngester(OmekaApiClient apiClient, OmekaConnectionSettings connection) : IOmekaMediaIngester
{
    public async Task<MediaIngestItemResult> IngestAsync(int itemId, DocumentMediaSnapshot media, CancellationToken cancellationToken)
    {
        if (media.GetSignedUrlAsync is null)
            return OmekaMediaPayload.Failure(media, "Δεν δόθηκε τρόπος έκδοσης προσωρινού URL για το αρχείο.");

        var signedUrl = await media.GetSignedUrlAsync(cancellationToken);
        if (!Uri.IsWellFormedUriString(signedUrl, UriKind.Absolute))
            return OmekaMediaPayload.Failure(media, "Το προσωρινό URL του αρχείου δεν είναι έγκυρο απόλυτο URI.");

        // BuildBody already set o:source to the filename, which is what keeps the SAS token out of
        // Omeka's database — without it Omeka stores the ingest_url as the source (PLAN.md §7.2).
        // store_original is left unsent: its default is already true.
        var body = OmekaMediaPayload.BuildBody(itemId, media, "url");
        body["ingest_url"] = signedUrl;

        using var response = await apiClient.PostAsync(connection, OmekaMediaPayload.Path, body, cancellationToken);
        return await OmekaMediaPayload.ReadResultAsync(response, media, cancellationToken);
    }
}
