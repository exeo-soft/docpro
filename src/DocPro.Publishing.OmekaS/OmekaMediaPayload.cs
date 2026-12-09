using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace DocPro.Publishing.OmekaS;

/// <summary>The parts of a media POST that are identical across all three ingesters (PLAN.md §7.2).</summary>
internal static class OmekaMediaPayload
{
    public const string Path = "api/media";

    /// <summary>
    /// <c>o:item</c> carries the id as a JSON number, matching what Omeka handed us when it created
    /// the item. <c>o:source</c> is always set to the original filename: for the url ingester that is
    /// the difference between Omeka storing a readable name and storing our SAS token in its own
    /// database (PLAN.md §7.2), and the other two are given it for consistency.
    /// </summary>
    public static Dictionary<string, object?> BuildBody(int itemId, DocumentMediaSnapshot media, string ingester) =>
        new(StringComparer.Ordinal)
        {
            ["o:ingester"] = ingester,
            ["o:item"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["o:id"] = itemId },
            ["o:source"] = media.FileName,
        };

    public static async Task<MediaIngestItemResult> ReadResultAsync(
        HttpResponseMessage response, DocumentMediaSnapshot media, CancellationToken cancellationToken)
    {
        // 200, not 201 — see CreateSucceeded on OmekaSPublishingTarget for why.
        if (!response.IsSuccessStatusCode)
            return Failure(media, string.Create(CultureInfo.InvariantCulture, $"Αποτυχία ανεβάσματος αρχείου ({(int)response.StatusCode})."));

        var created = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return !created.TryGetProperty("o:id", out var idProperty)
            ? Failure(media, "Η απάντηση του Omeka S δεν περιείχε o:id.")
            : new MediaIngestItemResult(media.CorrelationKey, Success: true, idProperty.GetRawText(), ErrorMessage: null);
    }

    public static MediaIngestItemResult Failure(DocumentMediaSnapshot media, string error) =>
        new(media.CorrelationKey, Success: false, ExternalMediaId: null, error);
}
