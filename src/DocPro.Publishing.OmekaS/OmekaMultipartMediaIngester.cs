namespace DocPro.Publishing.OmekaS;

/// <summary>
/// The default that works against any Omeka install (PLAN.md §7.2): the bytes go storage → app →
/// Omeka. Twice over the network, which is the price of needing no shared filesystem and no
/// publicly reachable storage.
/// </summary>
internal sealed class OmekaMultipartMediaIngester(OmekaApiClient apiClient, OmekaConnectionSettings connection) : IOmekaMediaIngester
{
    public async Task<MediaIngestItemResult> IngestAsync(int itemId, DocumentMediaSnapshot media, CancellationToken cancellationToken)
    {
        if (media.OpenReadAsync is null)
            return OmekaMediaPayload.Failure(media, "Δεν δόθηκε τρόπος ανάγνωσης του αρχείου.");

        var body = OmekaMediaPayload.BuildBody(itemId, media, "upload");
        // A string, not the number 0, because that is the form Omeka's own API documentation uses.
        body["file_index"] = "0";

        Stream stream;
        try
        {
            stream = await media.OpenReadAsync(cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            // The file is not what it claims to be (the host checks its signature as it opens it).
            // Retrying will not change that, so it fails on its own instead of as a batch-wide error
            // that would hold back every page after it.
            return OmekaMediaPayload.Failure(media, ex.Message);
        }

        await using var _ = stream;
        using var response = await apiClient.PostMultipartAsync(
            connection, OmekaMediaPayload.Path, body, stream, media.FileName, media.MimeType, cancellationToken);

        return await OmekaMediaPayload.ReadResultAsync(response, media, cancellationToken);
    }
}
