using System.Net;
using System.Text.Json;

using DocPro.Publishing.OmekaS;

namespace DocPro.OmekaProbe;

/// <summary>
/// Every read-only check the Phase 0 spike (PLAN.md §10) can make. Each probe either confirms an
/// assumption that <c>OmekaSPublishingTarget</c> already depends on, or dumps the raw JSON shape
/// so the write-side spike knows what it is aiming at.
/// </summary>
internal sealed partial class OmekaProbes(OmekaApiClient apiClient, OmekaConnectionSettings connection, string outputDirectory)
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    private readonly OmekaSPublishingTarget target = new(apiClient, connection);
    private readonly List<Finding> findings = [];

    /// <summary>Populated by the vocabularies probe; the property probes need it for the <c>o:term</c> fallback path.</summary>
    private readonly Dictionary<string, string> vocabularyPrefixesById = new(StringComparer.Ordinal);

    /// <summary>
    /// The JSON types a real item on this instance uses for <c>property_id</c> and for the
    /// <c>o:id</c> inside <c>o:item_set</c>. Recorded so the dry-run probe can compare them against
    /// what the target actually generates — <c>TryReadExistingMediaAsync</c> already treats
    /// string-vs-number as load-bearing, so the payload disagreeing with the live representation is
    /// worth catching automatically rather than by eye.
    /// </summary>
    private JsonValueKind? livePropertyIdKind;

    private JsonValueKind? liveItemSetIdKind;

    public async Task<IReadOnlyList<Finding>> RunAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDirectory);

        if (!await ProbeReachabilityAsync(cancellationToken))
        {
            Add(Verdict.Skip, "Everything else", "Skipped — the instance did not answer the first request.");
            return findings;
        }

        await ProbeCredentialsAsync(cancellationToken);

        var paging = await ProbePropertyPagingAsync(cancellationToken);
        await ProbePropertyShapeAsync(cancellationToken);
        var options = await ProbeListPropertiesAsync(paging, cancellationToken);
        await ProbeTermFilterAsync(options, cancellationToken);

        await ProbeCustomVocabsAsync(cancellationToken);
        await ProbeResourceTemplatesAsync(cancellationToken);
        var itemSetId = await ProbeItemSetsAsync(cancellationToken);
        var mediaId = await ProbeItemsAsync(cancellationToken);
        await ProbeMediaAsync(mediaId, cancellationToken);

        await ProbeDryRunPayloadAsync(options, itemSetId, cancellationToken);

        AddWriteSideReminders();
        return findings;
    }

    /// <summary>
    /// Level 1 of §6.3, minus the write. <c>TestConnectionAsync</c> itself is never called by this
    /// tool: it runs all three levels unconditionally, and level 3 POSTs an item.
    /// </summary>
    private async Task<bool> ProbeReachabilityAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/vocabularies", cancellationToken);
        await DumpAsync("vocabularies.json", response, cancellationToken);

        if (response.Error is not null)
        {
            Add(Verdict.Fail, "Instance is reachable", response.Error);
            return false;
        }

        if (response.Status != HttpStatusCode.OK)
        {
            Add(Verdict.Fail, "Instance is reachable", $"GET api/vocabularies returned {(int)response.Status}. If the URL you passed ends in '/api', drop that — OmekaApiClient appends 'api/' itself.");
            return false;
        }

        if (response.Json is not JsonElement json || json.ValueKind != JsonValueKind.Array)
        {
            Add(Verdict.Fail, "api/vocabularies returns a JSON array", $"Got {response.Json?.ValueKind.ToString() ?? "unparseable content"}.");
            return false;
        }

        foreach (var vocabulary in json.EnumerateArray())
        {
            if (vocabulary.TryGetProperty("o:id", out var id) &&
                vocabulary.TryGetProperty("o:prefix", out var prefix) &&
                prefix.ValueKind == JsonValueKind.String)
            {
                vocabularyPrefixesById[id.GetRawText()] = prefix.GetString()!;
            }
        }

        Add(
            vocabularyPrefixesById.Count > 0 ? Verdict.Pass : Verdict.Fail,
            "Vocabularies expose o:id + o:prefix (BuildVocabularyPrefixMapAsync)",
            $"{json.GetArrayLength()} vocabularies, {vocabularyPrefixesById.Count} with a usable prefix: {string.Join(", ", vocabularyPrefixesById.Values.Order(StringComparer.Ordinal))}");

        return true;
    }

    /// <summary>Level 2 of §6.3 — also read-only, unlike the level-3 write probe the target pairs it with.</summary>
    private async Task ProbeCredentialsAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/users", cancellationToken);

        if (response.Error is not null)
        {
            Add(Verdict.Fail, "Credentials are accepted (api/users)", response.Error);
            return;
        }

        Add(
            response.Status == HttpStatusCode.OK ? Verdict.Pass : Verdict.Fail,
            "Credentials are accepted (api/users)",
            response.Status == HttpStatusCode.OK
                ? "200 — key_identity/key_credential work as query-string parameters."
                : $"{(int)response.Status} — the key pair was rejected, or this Omeka does not expose api/users to it.");
    }

    private void AddWriteSideReminders()
    {
        Add(Verdict.Warn, "PUT /api/items preserves o:media (§11 pitfall 7)", "NOT CHECKED — needs a write. This is the assumption UpdateAsync's read-back mitigation exists for.");
        Add(Verdict.Warn, "POST /api/items accepts the generated payload", "NOT CHECKED — needs a write. Compare dry-run-payload.json against item-sample.json by hand in the meantime.");
        Add(Verdict.Warn, "POST /api/media multipart shape (data + file[0], file_index \"0\")", "NOT CHECKED — needs a write.");
    }

    private void Add(Verdict verdict, string assumption, string detail) =>
        findings.Add(new Finding(verdict, assumption, detail));

    private sealed record Response(HttpStatusCode Status, string Body, JsonElement? Json, string? Error)
    {
        public int ArrayLength => Json is JsonElement json && json.ValueKind == JsonValueKind.Array ? json.GetArrayLength() : -1;

        public JsonElement? FirstElement => ArrayLength > 0 ? Json!.Value[0] : null;
    }

    private async Task<Response> GetAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await apiClient.GetAsync(connection, path, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            JsonElement? json = null;
            try
            {
                using var document = JsonDocument.Parse(body);
                json = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Left null on purpose — an HTML error page from a proxy is itself the finding.
            }

            return new Response(response.StatusCode, body, json, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No status at all — the request never produced a response. Callers check Error first.
            return new Response(default, string.Empty, null, Redactor.Redact(ex.Message));
        }
    }

    private async Task DumpAsync(string fileName, Response response, CancellationToken cancellationToken)
    {
        if (response.Body.Length == 0)
            return;

        var text = response.Json is JsonElement json ? JsonSerializer.Serialize(json, PrettyJson) : response.Body;
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, fileName), Redactor.Redact(text), cancellationToken);
    }

    private static string DescribeKeys(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
            ? string.Join(", ", element.EnumerateObject().Select(property => property.Name))
            : element.ValueKind.ToString();

    /// <summary>Mirrors <c>TryBuildPropertyOption</c>'s own logic so a mismatch here means a mismatch there.</summary>
    private string? TermOf(JsonElement property)
    {
        if (property.TryGetProperty("o:term", out var term) && term.ValueKind == JsonValueKind.String)
            return term.GetString();

        if (!property.TryGetProperty("o:local_name", out var localName) || localName.ValueKind != JsonValueKind.String)
            return null;
        if (!property.TryGetProperty("o:vocabulary", out var vocabulary) || !vocabulary.TryGetProperty("o:id", out var vocabularyId))
            return null;
        if (!vocabularyPrefixesById.TryGetValue(vocabularyId.GetRawText(), out var prefix))
            return null;

        return $"{prefix}:{localName.GetString()}";
    }
}
