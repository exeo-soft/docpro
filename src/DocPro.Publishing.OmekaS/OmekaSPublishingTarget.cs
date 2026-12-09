using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DocPro.Publishing.OmekaS;

/// <summary>The one <see cref="IPublishingTarget"/> implementation (PLAN.md §6.1). Connection settings are a snapshot at construction time — callers (the resolver in <c>DocPro.Data</c>) build a fresh instance per use.</summary>
public sealed class OmekaSPublishingTarget(OmekaApiClient apiClient, OmekaConnectionSettings connection) : IPublishingTarget
{
    // A fresh Omeka S install has no title on this — it's immediately deleted, so leaving it
    // untitled avoids assuming any particular property_id maps to dcterms:title (PLAN.md §11
    // pitfall 2: never hardcode property IDs).
    private static readonly Dictionary<string, object?> ConnectionProbeItem = new(StringComparer.Ordinal)
    {
        ["o:is_public"] = false,
    };

    private const int DiscoveryPageSize = 100;
    private const int MaxDiscoveryPages = 50;

    private static readonly JsonSerializerOptions DryRunPreviewJsonOptions = new() { WriteIndented = true };

    private readonly Dictionary<MediaIngestMode, IOmekaMediaIngester> _ingesters = new()
    {
        [MediaIngestMode.Multipart] = new OmekaMultipartMediaIngester(apiClient, connection),
        [MediaIngestMode.Sideload] = new OmekaSideloadMediaIngester(apiClient, connection),
        [MediaIngestMode.SignedUrl] = new OmekaSignedUrlMediaIngester(apiClient, connection),
    };

    /// <summary>
    /// The resilience handler registered around <see cref="OmekaApiClient"/>'s <c>HttpClient</c>
    /// (PLAN.md §11 pitfall 5) can surface a network failure as something other than
    /// <see cref="HttpRequestException"/> — e.g. Polly's own <c>TimeoutRejectedException</c> once
    /// retries are exhausted. This class's whole job at these call sites is to turn any such
    /// failure into a typed result, so every transient failure is caught here except a genuine
    /// cancellation the caller itself requested.
    /// </summary>
    private static bool IsTransientFailure(Exception ex, CancellationToken callerToken) =>
        ex is not OperationCanceledException || !callerToken.IsCancellationRequested;

    /// <summary>
    /// Omeka answers a successful create with <c>200 OK</c>, never <c>201 Created</c>: its
    /// <c>ApiController::create()</c> sets no status at all, and <c>ApiJsonStrategy</c> only
    /// distinguishes "the response has content" (200) from "it does not" (204). Demanding 201 here
    /// reported every successful write as a permission failure — and, at the two probe call sites,
    /// skipped the cleanup that deletes what was just created. Every create path therefore accepts
    /// any success status and treats <c>o:id</c> coming back in the body as the real confirmation.
    /// </summary>
    private static bool CreateSucceeded(HttpResponseMessage response) => response.IsSuccessStatusCode;

    /// <summary>
    /// Pulls <c>o:id</c> out of a create response without first asking whether the status was what
    /// we expected. The two write probes delete whatever they create, and that cleanup has to
    /// survive Omeka answering in a way we did not predict — otherwise a surprising status leaves a
    /// stray item behind on somebody's live catalogue.
    /// </summary>
    private static async Task<string?> TryReadCreatedIdAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var created = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            return created.ValueKind == JsonValueKind.Object && created.TryGetProperty("o:id", out var idProperty)
                ? idProperty.GetRawText()
                : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // A proxy's HTML error page, or an empty 204. Neither is an id.
            return null;
        }
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        HttpStatusCode reachableStatus;
        try
        {
            using var response = await apiClient.GetAsync(connection, "api/vocabularies", cancellationToken);
            reachableStatus = response.StatusCode;
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new ConnectionTestResult(IsReachable: false, IsAuthenticated: false, CanWrite: false, ex.Message);
        }

        // 401/403 still prove the server is a real Omeka S API responding at this URL — only
        // "reachable" is being tested here, not credentials yet.
        if (reachableStatus is not (HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
            return new ConnectionTestResult(IsReachable: false, IsAuthenticated: false, CanWrite: false, string.Create(CultureInfo.InvariantCulture, $"Μη αναμενόμενη απάντηση από το Omeka S API ({(int)reachableStatus})."));

        HttpStatusCode authenticatedStatus;
        try
        {
            using var response = await apiClient.GetAsync(connection, "api/users", cancellationToken);
            authenticatedStatus = response.StatusCode;
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new ConnectionTestResult(IsReachable: true, IsAuthenticated: false, CanWrite: false, ex.Message);
        }

        return authenticatedStatus != HttpStatusCode.OK
            ? new ConnectionTestResult(IsReachable: true, IsAuthenticated: false, CanWrite: false, string.Create(CultureInfo.InvariantCulture, $"Μη έγκυρα διαπιστευτήρια ({(int)authenticatedStatus})."))
            : await TestWriteAccessAsync(cancellationToken);
    }

    public async Task<PublishResult> PublishAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var body = await BuildPayloadBodyAsync(snapshot, connection.PublishAsPublic, warnings, cancellationToken);
        if (body is null)
            return new PublishResult(Success: false, ExternalItemId: null, "Δεν ήταν δυνατή η επίλυση του property dcterms:title στο Omeka S.", warnings);

        try
        {
            using var response = await apiClient.PostAsync(connection, "api/items", body, cancellationToken);
            if (!CreateSucceeded(response))
                return new PublishResult(Success: false, ExternalItemId: null, string.Create(CultureInfo.InvariantCulture, $"Αποτυχία δημοσίευσης ({(int)response.StatusCode})."), warnings);

            var created = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var externalId = created.TryGetProperty("o:id", out var idProperty) ? idProperty.GetRawText() : null;
            return externalId is null
                ? new PublishResult(Success: false, ExternalItemId: null, "Η απάντηση του Omeka S δεν περιείχε o:id.", warnings)
                : new PublishResult(Success: true, externalId, ErrorMessage: null, warnings);
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new PublishResult(Success: false, ExternalItemId: null, ex.Message, warnings);
        }
    }

    /// <summary>
    /// PLAN.md §11 pitfall 7, still unverified against a real instance: a PUT is believed to replace
    /// the whole item representation, dropping any <c>o:media</c> the payload doesn't mention. DocPro
    /// now ingests media of its own (§7.2), so there is very much something to lose: the item is read
    /// back first and its existing media carried into the payload, which also covers anything a
    /// curator attached by hand on the Omeka side. When that read fails the PUT is not sent at all:
    /// a failed update is retried by the outbox, deleted files are not coming back.
    /// </summary>
    public async Task<PublishResult> UpdateAsync(string externalItemId, DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var body = await BuildPayloadBodyAsync(snapshot, connection.PublishAsPublic, warnings, cancellationToken);
        if (body is null)
            return new PublishResult(Success: false, ExternalItemId: null, "Δεν ήταν δυνατή η επίλυση του property dcterms:title στο Omeka S.", warnings);

        var existingMedia = await TryReadExistingMediaAsync(externalItemId, cancellationToken);
        if (existingMedia is null)
            return new PublishResult(Success: false, ExternalItemId: null, $"Δεν ήταν δυνατή η ανάγνωση της εγγραφής {externalItemId} πριν την ενημέρωση· η ενημέρωση αναβλήθηκε ώστε να μη χαθούν τα συνημμένα αρχεία της.", warnings);

        if (existingMedia.Length > 0)
            body["o:media"] = existingMedia;

        try
        {
            using var response = await apiClient.PutAsync(connection, $"api/items/{externalItemId}", body, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
                return new PublishResult(Success: false, ExternalItemId: null, string.Create(CultureInfo.InvariantCulture, $"Αποτυχία ενημέρωσης ({(int)response.StatusCode})."), warnings);

            var updated = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var returnedId = updated.TryGetProperty("o:id", out var idProperty) ? idProperty.GetRawText() : externalItemId;
            return new PublishResult(Success: true, returnedId, ErrorMessage: null, warnings);
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new PublishResult(Success: false, ExternalItemId: null, ex.Message, warnings);
        }
    }

    /// <summary>Null means "couldn't read the item" — deliberately distinct from an empty array, which means "read it, it has no media".</summary>
    private async Task<Dictionary<string, object?>[]?> TryReadExistingMediaAsync(string externalItemId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await apiClient.GetAsync(connection, $"api/items/{externalItemId}", cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            var item = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (!item.TryGetProperty("o:media", out var media) || media.ValueKind != JsonValueKind.Array)
                return [];

            // Clone rather than GetRawText: the id has to go back up as the same JSON type Omeka
            // gave us. Re-serialising it as the string "101" would very likely be rejected — and
            // silently losing the media is exactly what reading the item was meant to prevent.
            return [.. media.EnumerateArray()
                .Where(entry => entry.TryGetProperty("o:id", out _))
                .Select(entry => new Dictionary<string, object?>(StringComparer.Ordinal) { ["o:id"] = entry.GetProperty("o:id").Clone() })];
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return null;
        }
    }

    public async Task<UnpublishResult> UnpublishAsync(string externalItemId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await apiClient.DeleteAsync(connection, $"api/items/{externalItemId}", cancellationToken);
            // 404 means it's already gone on the Omeka side — that's the desired end state, not a failure.
            return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.NotFound
                ? new UnpublishResult(Success: true, ErrorMessage: null)
                : new UnpublishResult(Success: false, string.Create(CultureInfo.InvariantCulture, $"Αποτυχία απόσυρσης ({(int)response.StatusCode})."));
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new UnpublishResult(Success: false, ex.Message);
        }
    }

    public async Task<ItemExistenceResult> ItemExistsAsync(string externalItemId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await apiClient.GetAsync(connection, $"api/items/{externalItemId}", cancellationToken);
            return response.StatusCode switch
            {
                HttpStatusCode.OK => new ItemExistenceResult(ItemExistence.Exists, ErrorMessage: null),
                HttpStatusCode.NotFound => new ItemExistenceResult(ItemExistence.Missing, ErrorMessage: null),
                // Anything else — a 401 after a key rotation, a 500, a proxy's error page — says
                // nothing about the item. Reporting Missing here would make reconciliation
                // re-publish the whole catalogue over one bad afternoon.
                var status => new ItemExistenceResult(ItemExistence.Unknown, string.Create(CultureInfo.InvariantCulture, $"Μη αναμενόμενη απάντηση ({(int)status}).")),
            };
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new ItemExistenceResult(ItemExistence.Unknown, ex.Message);
        }
    }

    /// <summary>
    /// Two requests: the media resource for its original file URL, then the file itself.
    /// </summary>
    public async Task<MediaDownload?> DownloadMediaAsync(string externalMediaId, CancellationToken cancellationToken = default)
    {
        if (!int.TryParse(externalMediaId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mediaId))
            return null;

        try
        {
            using var response = await apiClient.GetAsync(connection, string.Create(CultureInfo.InvariantCulture, $"api/media/{mediaId}"), cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;

            var media = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (media.ValueKind != JsonValueKind.Object)
                return null;

            var fileUrl = StringAt(media, "o:original_url");

            // Absolute in every response seen so far; resolved against the base URL in case an
            // install is configured to hand back relative paths.
            if (fileUrl is null || !Uri.TryCreate(new Uri(connection.BaseUrl.TrimEnd('/') + "/"), fileUrl, out var fileUri)
                || fileUri.Scheme is not ("http" or "https"))
                return null;

            using var file = await apiClient.GetFileAsync(fileUri, cancellationToken);
            if (!file.IsSuccessStatusCode)
                return null;

            var content = await file.Content.ReadAsByteArrayAsync(cancellationToken);
            var contentType = file.Content.Headers.ContentType?.MediaType
                ?? StringAt(media, "o:media_type")
                ?? "application/octet-stream";

            return new MediaDownload(content, contentType);
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return null;
        }
    }

    private static string? StringAt(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return null;
        }

        return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    }

    /// <summary>
    /// Walks the batch one file at a time (PLAN.md §7.2). A rejected file is recorded and the batch
    /// carries on — a 300-page book shouldn't stall on page 7. A network failure stops it instead:
    /// the next file would fail the same way, only slower, having dragged its own bytes through the
    /// resilience handler's retries first. Either way the successes so far come back, so a retry
    /// re-sends only what is genuinely still missing.
    /// </summary>
    public async Task<MediaIngestResult> IngestMediaAsync(
        string externalItemId,
        IReadOnlyList<DocumentMediaSnapshot> media,
        CancellationToken cancellationToken = default)
    {
        // The id came from Omeka as a JSON number and goes back as one; anything else means our own
        // stored value is corrupt, which is a fact about the whole batch rather than about one file.
        if (!int.TryParse(externalItemId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId))
            return new MediaIngestResult([], $"Μη έγκυρο αναγνωριστικό τεκμηρίου Omeka S: '{externalItemId}'.");

        var results = new List<MediaIngestItemResult>(media.Count);
        foreach (var file in media)
        {
            try
            {
                results.Add(await _ingesters[file.Mode].IngestAsync(itemId, file, cancellationToken));
            }
            catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
            {
                return new MediaIngestResult(results, ex.Message);
            }
        }

        return new MediaIngestResult(results);
    }

    public async Task<IReadOnlyList<PublishingPropertyOption>> ListPropertiesAsync(CancellationToken cancellationToken = default) =>
        await ReadPropertiesAsync(strict: false, cancellationToken) ?? [];

    public async Task<IReadOnlyList<PublishingItemSetOption>> ListItemSetsAsync(CancellationToken cancellationToken = default) =>
        await ReadAllPagesAsync("api/item_sets", TryBuildItemSetOption, cancellationToken) ?? [];

    public async Task<IReadOnlyList<PublishingVocabularyOption>> ListVocabulariesAsync(CancellationToken cancellationToken = default) =>
        await ReadCustomVocabsAsync(cancellationToken) ?? [];

    public async Task<IReadOnlyList<PublishingTemplateOption>> ListResourceTemplatesAsync(CancellationToken cancellationToken = default) =>
        await ReadResourceTemplatesAsync(strict: false, cancellationToken) ?? [];

    public async Task<PublishingSchemaReadResult> ReadSchemaAsync(CancellationToken cancellationToken = default)
    {
        var itemSets = await ReadAllPagesAsync("api/item_sets", TryBuildItemSetOption, cancellationToken);
        if (itemSets is null)
            return PublishingSchemaReadResult.Failed("Αποτυχία ανάγνωσης των item sets από το Omeka S.");

        var templates = await ReadResourceTemplatesAsync(strict: true, cancellationToken);
        if (templates is null)
            return PublishingSchemaReadResult.Failed("Αποτυχία ανάγνωσης των resource templates από το Omeka S.");

        // Vocabularies are optional: an instance that uses none has no reason to have the module,
        // and whatever it answers for a resource it lacks is no reason to block the import. The
        // import never retires a vocabulary, so an empty list here cannot delete anything. Only a
        // template that actually points at a custom vocab makes the read mandatory — without the
        // terms, its select fields would be re-imported as free text.
        var vocabularies = await ReadCustomVocabsAsync(cancellationToken);
        if (vocabularies is null)
        {
            if (templates.SelectMany(template => template.Properties).Any(UsesCustomVocab))
                return PublishingSchemaReadResult.Failed("Αποτυχία ανάγνωσης των custom vocabs από το Omeka S, ενώ κάποιο resource template τα χρησιμοποιεί.");
            vocabularies = [];
        }

        return PublishingSchemaReadResult.Succeeded(new PublishingSchema(itemSets, vocabularies, templates));
    }

    private static bool UsesCustomVocab(PublishingPropertyOption property) =>
        property.DataTypes.Any(dataType => dataType.StartsWith("customvocab:", StringComparison.Ordinal));

    /// <summary>
    /// Custom vocabs come from the optional Custom Vocab module. A fresh install without it has no
    /// <c>custom_vocabs</c> resource at all — Omeka answers 500 "The API does not support the
    /// "custom_vocabs" resource." — and that is a complete answer: no vocabs. Only asked after a
    /// failed read, so a healthy instance pays no extra round trip, and anything else that fails
    /// stays a failure.
    /// </summary>
    private async Task<List<PublishingVocabularyOption>?> ReadCustomVocabsAsync(CancellationToken cancellationToken)
    {
        var vocabularies = await ReadAllPagesAsync("api/custom_vocabs", TryBuildVocabularyOption, cancellationToken);
        if (vocabularies is not null)
            return vocabularies;

        return await IsResourceUnsupportedAsync("custom_vocabs", cancellationToken) ? [] : null;
    }

    /// <summary>Whether Omeka says it has no such API resource — i.e. the module that adds it is not installed.</summary>
    private async Task<bool> IsResourceUnsupportedAsync(string resource, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await apiClient.GetAsync(connection, $"api/{resource}?per_page=1", cancellationToken);
            return await OmekaResilience.IsUnsupportedResourceAsync(response, cancellationToken);
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return false;
        }
    }

    /// <summary>
    /// Null when any page of properties could not be read. The vocabulary prefixes only matter
    /// for the fallback path, so losing them is tolerated for a dropdown; a <paramref name="strict"/>
    /// read fails instead, since it would silently drop every property that needs them.
    /// </summary>
    private async Task<List<PublishingPropertyOption>?> ReadPropertiesAsync(bool strict, CancellationToken cancellationToken)
    {
        var vocabularyPrefixesById = await BuildVocabularyPrefixMapAsync(cancellationToken);
        if (vocabularyPrefixesById is null)
        {
            if (strict)
                return null;
            vocabularyPrefixesById = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return await ReadAllPagesAsync("api/properties", property => TryBuildPropertyOption(property, vocabularyPrefixesById), cancellationToken);
    }

    /// <summary>
    /// A template names its properties by numeric id only, so the full property list is fetched
    /// first to turn those back into terms. One extra round trip per call, against a list the
    /// caller almost always wants anyway. Null when any part of that could not be read.
    /// </summary>
    private async Task<List<PublishingTemplateOption>?> ReadResourceTemplatesAsync(bool strict, CancellationToken cancellationToken)
    {
        var properties = await ReadPropertiesAsync(strict, cancellationToken);
        if (properties is null)
            return null;

        var propertiesById = new Dictionary<string, PublishingPropertyOption>(StringComparer.Ordinal);
        foreach (var property in properties)
            propertiesById[property.PropertyId] = property;

        return await ReadAllPagesAsync("api/resource_templates", template => TryBuildTemplateOption(template, propertiesById), cancellationToken);
    }

    /// <summary>
    /// Walks a collection endpoint to its end. Never trust page 1 alone (PLAN.md §11 pitfall 1):
    /// keep paging until a page comes back short of <c>per_page</c>. Shared by every discovery
    /// read, so none of them can quietly forget to page.
    /// </summary>
    /// <remarks>
    /// Returns null on the first failure rather than the pages read so far: the schema import
    /// retires whatever is not listed, so it must be able to tell "short" from "complete". The
    /// <c>List*</c> methods coalesce that to empty — admin dropdowns keep the "empty on failure,
    /// never throws" contract the discovery half of <see cref="IPublishingTarget"/> declares.
    /// Running past <see cref="MaxDiscoveryPages"/> counts as a failure too, since the list may go on.
    /// </remarks>
    private async Task<List<T>?> ReadAllPagesAsync<T>(string path, Func<JsonElement, T?> select, CancellationToken cancellationToken)
        where T : class
    {
        var results = new List<T>();

        for (var page = 1; page <= MaxDiscoveryPages; page++)
        {
            JsonElement elements;
            try
            {
                using var response = await apiClient.GetAsync(
                    connection,
                    string.Create(CultureInfo.InvariantCulture, $"{path}?page={page}&per_page={DiscoveryPageSize}"),
                    cancellationToken);

                if (response.StatusCode != HttpStatusCode.OK)
                    return null;

                elements = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            }
            catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
            {
                return null;
            }

            if (elements.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var element in elements.EnumerateArray())
            {
                var item = select(element);
                if (item is not null)
                    results.Add(item);
            }

            if (elements.GetArrayLength() < DiscoveryPageSize)
                return results;
        }

        return null;
    }

    private static PublishingItemSetOption? TryBuildItemSetOption(JsonElement itemSet)
    {
        if (!itemSet.TryGetProperty("o:id", out var idProperty))
            return null;

        var name = ReadResourceTitle(itemSet);
        return name is null ? null : new PublishingItemSetOption(idProperty.GetRawText(), name);
    }

    /// <summary>
    /// Omeka derives <c>o:title</c> from whichever property the resource template nominates, so it
    /// is absent on a resource created without one. The dcterms:title value object is the fallback:
    /// item sets provisioned through the API have that and nothing else.
    /// </summary>
    private static string? ReadResourceTitle(JsonElement resource)
    {
        return resource.TryGetProperty("o:title", out var title) && title.ValueKind == JsonValueKind.String
            ? title.GetString()
            : resource.TryGetProperty("dcterms:title", out var values) &&
            values.ValueKind == JsonValueKind.Array &&
            values.GetArrayLength() > 0 &&
            values[0].TryGetProperty("@value", out var value) &&
            value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static PublishingVocabularyOption? TryBuildVocabularyOption(JsonElement vocabulary)
    {
        return !vocabulary.TryGetProperty("o:id", out var idProperty)
            ? null
            : !vocabulary.TryGetProperty("o:label", out var labelProperty) || labelProperty.ValueKind != JsonValueKind.String
            ? null
            : new PublishingVocabularyOption(idProperty.GetRawText(), labelProperty.GetString()!, ReadVocabularyTerms(vocabulary));
    }

    /// <summary>
    /// The CustomVocab module holds a terms list as one newline-separated string — the same shape
    /// the admin UI's "Terms" mode shows. Its other two modes store URIs or a set of items
    /// instead, which carry no literal terms; those come back empty rather than guessed at.
    /// </summary>
    private static IReadOnlyList<string> ReadVocabularyTerms(JsonElement vocabulary)
    {
        if (!vocabulary.TryGetProperty("o:terms", out var terms))
            return [];

        // Not yet confirmed against a real instance which of these the installed module version
        // uses, so both are accepted.
        return terms.ValueKind == JsonValueKind.Array
            ? [.. terms.EnumerateArray().Where(term => term.ValueKind == JsonValueKind.String).Select(term => term.GetString()!)]
            : terms.ValueKind == JsonValueKind.String
            ? [.. terms.GetString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
            : [];
    }

    private static PublishingTemplateOption? TryBuildTemplateOption(JsonElement template, Dictionary<string, PublishingPropertyOption> propertiesById)
    {
        if (!template.TryGetProperty("o:id", out var idProperty))
            return null;
        if (!template.TryGetProperty("o:label", out var labelProperty) || labelProperty.ValueKind != JsonValueKind.String)
            return null;

        var properties = new List<PublishingPropertyOption>();
        if (template.TryGetProperty("o:resource_template_property", out var templateProperties) &&
            templateProperties.ValueKind == JsonValueKind.Array)
        {
            foreach (var templateProperty in templateProperties.EnumerateArray())
            {
                if (!templateProperty.TryGetProperty("o:property", out var propertyRef) ||
                    !propertyRef.TryGetProperty("o:id", out var propertyId) ||
                    !propertiesById.TryGetValue(propertyId.GetRawText(), out var property))
                {
                    // A property the vocabulary walk did not return — a template pointing at a
                    // vocabulary that has since been removed. Skipping beats inventing a term.
                    continue;
                }

                // The alternate label is what the curator called this field in Omeka; prefer it
                // over the vocabulary's generic label, since it is what they expect to see.
                var alternateLabel = templateProperty.TryGetProperty("o:alternate_label", out var alternate) && alternate.ValueKind == JsonValueKind.String
                    ? alternate.GetString()
                    : null;

                properties.Add(property with
                {
                    Label = string.IsNullOrWhiteSpace(alternateLabel) ? property.Label : alternateLabel,
                    IsRequired = templateProperty.TryGetProperty("o:is_required", out var required) && required.ValueKind == JsonValueKind.True,
                    DataTypes = ReadTemplatePropertyDataTypes(templateProperty),
                });
            }
        }

        return new PublishingTemplateOption(idProperty.GetRawText(), labelProperty.GetString()!, properties);
    }

    /// <summary>
    /// Newer Omeka S versions allow several data types per template property and send an array;
    /// older ones send a single string, or null for "any". All three shapes are accepted.
    /// </summary>
    private static IReadOnlyList<string> ReadTemplatePropertyDataTypes(JsonElement templateProperty)
    {
        return !templateProperty.TryGetProperty("o:data_type", out var dataType)
            ? []
            : dataType.ValueKind == JsonValueKind.Array
            ? [.. dataType.EnumerateArray().Where(type => type.ValueKind == JsonValueKind.String).Select(type => type.GetString()!)]
            : dataType.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(dataType.GetString())
            ? [dataType.GetString()!]
            : [];
    }

    public async Task<DryRunPreviewResult> BuildDryRunPreviewAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var body = await BuildPayloadBodyAsync(snapshot, connection.PublishAsPublic, warnings, cancellationToken);
        var payloadJson = JsonSerializer.Serialize(body ?? new Dictionary<string, object?>(StringComparer.Ordinal), DryRunPreviewJsonOptions);
        return new DryRunPreviewResult(payloadJson, warnings);
    }

    public async Task<DryRunPushResult> TestPushAsync(DocumentPublishingSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var body = await BuildPayloadBodyAsync(snapshot, isPublic: false, warnings, cancellationToken);
        if (body is null)
            return new DryRunPushResult(Success: false, "Δεν ήταν δυνατή η επίλυση του property dcterms:title στο Omeka S.", warnings);

        string? probeItemId = null;
        try
        {
            using var createResponse = await apiClient.PostAsync(connection, "api/items", body, cancellationToken);

            // Read the id first, so the finally block can clean up even on a status we did not expect.
            probeItemId = await TryReadCreatedIdAsync(createResponse, cancellationToken);

            return !CreateSucceeded(createResponse)
                ? new DryRunPushResult(Success: false, string.Create(CultureInfo.InvariantCulture, $"Αποτυχία δημιουργίας δοκιμαστικής εγγραφής ({(int)createResponse.StatusCode})."), warnings)
                : probeItemId is not null
                ? new DryRunPushResult(Success: true, ErrorMessage: null, warnings)
                : new DryRunPushResult(Success: false, "Η απάντηση του Omeka S δεν περιείχε o:id.", warnings);
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new DryRunPushResult(Success: false, ex.Message, warnings);
        }
        finally
        {
            if (probeItemId is not null)
            {
                try
                {
                    using var _ = await apiClient.DeleteAsync(connection, $"api/items/{probeItemId}", cancellationToken);
                }
                catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
                {
                    // Best-effort cleanup — a leftover probe item is cosmetic, not a correctness problem.
                }
            }
        }
    }

    /// <summary>
    /// Null only when <c>dcterms:title</c>'s property id can't be resolved — every other failure
    /// (a skipped field) is reported as a warning instead, since a partial payload is still useful
    /// to preview.
    /// </summary>
    private async Task<Dictionary<string, object?>?> BuildPayloadBodyAsync(DocumentPublishingSnapshot snapshot, bool isPublic, List<string> warnings, CancellationToken cancellationToken)
    {
        var titlePropertyId = await TryResolvePropertyIdAsync("dcterms:title", cancellationToken);
        if (titlePropertyId is null)
        {
            warnings.Add("Δεν βρέθηκε το property dcterms:title στο Omeka S.");
            return null;
        }

        var body = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["o:is_public"] = isPublic,
            ["dcterms:title"] = new[]
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["type"] = "literal",
                    ["property_id"] = titlePropertyId,
                    ["@value"] = snapshot.Title,
                },
            },
        };

        if (snapshot.ResourceTemplateExternalId is string resourceTemplateId)
            body["o:resource_template"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["o:id"] = resourceTemplateId };

        if (snapshot.ItemSetExternalIds.Count > 0)
        {
            body["o:item_set"] = snapshot.ItemSetExternalIds
                .Select(id => new Dictionary<string, object?>(StringComparer.Ordinal) { ["o:id"] = id })
                .ToArray();
        }

        foreach (var fieldValue in snapshot.FieldValues)
        {
            var valueObjects = BuildFieldValueObjects(fieldValue, warnings);
            if (valueObjects.Count == 0)
                continue;

            body[fieldValue.TargetTerm] = body.TryGetValue(fieldValue.TargetTerm, out var existing) && existing is Dictionary<string, object?>[] existingValues
                ? [.. existingValues, .. valueObjects]
                : valueObjects.ToArray();
        }

        return body;
    }

    private static List<Dictionary<string, object?>> BuildFieldValueObjects(DocumentPublishingFieldValue fieldValue, List<string> warnings)
    {
        IReadOnlyList<string> entries = fieldValue.JoinMultipleValues
            ? [string.Join(", ", fieldValue.Values)]
            : fieldValue.Values;

        var valueObjects = new List<Dictionary<string, object?>>();
        foreach (var value in entries)
        {
            // fieldValue.ValueType is PublishingValueType.ToString() from DocPro.DynamicForms — a
            // plain string on purpose, to avoid a new cross-engine dependency (PLAN.md §3.2).
            var valueObject = fieldValue.ValueType switch
            {
                "Literal" => new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["type"] = "literal",
                    ["property_id"] = fieldValue.TargetPropertyId,
                    ["@value"] = value,
                    ["@language"] = fieldValue.Language,
                },
                "Uri" => new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["type"] = "uri",
                    ["property_id"] = fieldValue.TargetPropertyId,
                    ["@id"] = value,
                },
                "Resource" => BuildResourceValueObject(fieldValue, value, warnings),
                "CustomVocab" => BuildCustomVocabValueObject(fieldValue, value, warnings),
                _ => null,
            };

            if (valueObject is not null)
                valueObjects.Add(valueObject);
        }

        return valueObjects;
    }

    private static Dictionary<string, object?>? BuildResourceValueObject(DocumentPublishingFieldValue fieldValue, string value, List<string> warnings)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var resourceId))
        {
            warnings.Add($"Το πεδίο '{fieldValue.TargetTerm}' έχει τύπο τιμής Resource αλλά η τιμή '{value}' δεν είναι έγκυρο id — παραλείφθηκε.");
            return null;
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["type"] = "resource",
            ["property_id"] = fieldValue.TargetPropertyId,
            ["value_resource_id"] = resourceId,
        };
    }

    private static Dictionary<string, object?>? BuildCustomVocabValueObject(DocumentPublishingFieldValue fieldValue, string value, List<string> warnings)
    {
        if (fieldValue.CustomVocabId is null)
        {
            warnings.Add($"Το πεδίο '{fieldValue.TargetTerm}' είναι τύπου CustomVocab αλλά το λεξικό του δεν έχει γίνει provisioned ακόμα — παραλείφθηκε.");
            return null;
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["type"] = $"customvocab:{fieldValue.CustomVocabId}",
            ["property_id"] = fieldValue.TargetPropertyId,
            ["@value"] = value,
        };
    }

    /// <summary>
    /// Not confirmed against a real instance: whether a property representation includes a
    /// ready-made <c>o:term</c>, or only <c>o:local_name</c> + a nested <c>o:vocabulary</c>
    /// reference. This map covers the fallback path; properties whose vocabulary isn't in it are
    /// skipped rather than guessed at. Null when the vocabulary list itself could not be read.
    /// </summary>
    private async Task<Dictionary<string, string>?> BuildVocabularyPrefixMapAsync(CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var response = await apiClient.GetAsync(connection, "api/vocabularies", cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            var vocabularies = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (vocabularies.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var vocabulary in vocabularies.EnumerateArray())
            {
                if (vocabulary.TryGetProperty("o:id", out var idProperty) &&
                    vocabulary.TryGetProperty("o:prefix", out var prefixProperty) &&
                    prefixProperty.ValueKind == JsonValueKind.String)
                {
                    map[idProperty.GetRawText()] = prefixProperty.GetString()!;
                }
            }

            return map;
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return null;
        }
    }

    private static PublishingPropertyOption? TryBuildPropertyOption(JsonElement property, Dictionary<string, string> vocabularyPrefixesById)
    {
        if (!property.TryGetProperty("o:id", out var idProperty))
            return null;
        var propertyId = idProperty.GetRawText();

        var term = property.TryGetProperty("o:term", out var termProperty) && termProperty.ValueKind == JsonValueKind.String
            ? termProperty.GetString()
            : null;

        if (term is null)
        {
            if (!property.TryGetProperty("o:local_name", out var localNameProperty) || localNameProperty.ValueKind != JsonValueKind.String)
                return null;
            if (!property.TryGetProperty("o:vocabulary", out var vocabularyRef) || !vocabularyRef.TryGetProperty("o:id", out var vocabularyIdProperty))
                return null;
            if (!vocabularyPrefixesById.TryGetValue(vocabularyIdProperty.GetRawText(), out var prefix))
                return null;

            term = $"{prefix}:{localNameProperty.GetString()}";
        }

        var label = property.TryGetProperty("o:label", out var labelProperty) && labelProperty.ValueKind == JsonValueKind.String
            ? labelProperty.GetString()!
            : term;

        return new PublishingPropertyOption(term, propertyId, label);
    }

    /// <summary>
    /// Never hardcode a property id (PLAN.md §11 pitfall 2) — even for a core Dublin Core term
    /// like dcterms:title, its numeric id isn't guaranteed stable across installs.
    /// </summary>
    private async Task<int?> TryResolvePropertyIdAsync(string term, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await apiClient.GetAsync(connection, $"api/properties?term={Uri.EscapeDataString(term)}", cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            var properties = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (properties.ValueKind != JsonValueKind.Array || properties.GetArrayLength() == 0)
                return null;

            var first = properties[0];
            return first.TryGetProperty("o:id", out var idProperty) && idProperty.TryGetInt32(out var id) ? id : null;
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return null;
        }
    }

    private async Task<ConnectionTestResult> TestWriteAccessAsync(CancellationToken cancellationToken)
    {
        string? probeItemId = null;
        try
        {
            using var createResponse = await apiClient.PostAsync(connection, "api/items", ConnectionProbeItem, cancellationToken);

            // Read the id first, so the finally block can clean up even on a status we did not expect.
            probeItemId = await TryReadCreatedIdAsync(createResponse, cancellationToken);

            return !CreateSucceeded(createResponse)
                ? new ConnectionTestResult(IsReachable: true, IsAuthenticated: true, CanWrite: false, string.Create(CultureInfo.InvariantCulture, $"Δεν ήταν δυνατή η δημιουργία δοκιμαστικής εγγραφής ({(int)createResponse.StatusCode})."))
                : probeItemId is not null
                ? new ConnectionTestResult(IsReachable: true, IsAuthenticated: true, CanWrite: true, ErrorMessage: null)
                : new ConnectionTestResult(IsReachable: true, IsAuthenticated: true, CanWrite: false, "Η απάντηση του Omeka S δεν περιείχε o:id.");
        }
        catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
        {
            return new ConnectionTestResult(IsReachable: true, IsAuthenticated: true, CanWrite: false, ex.Message);
        }
        finally
        {
            if (probeItemId is not null)
            {
                try
                {
                    using var _ = await apiClient.DeleteAsync(connection, $"api/items/{probeItemId}", cancellationToken);
                }
                catch (Exception ex) when (IsTransientFailure(ex, cancellationToken))
                {
                    // Best-effort cleanup — a leftover probe item is cosmetic, not a correctness problem.
                }
            }
        }
    }
}
