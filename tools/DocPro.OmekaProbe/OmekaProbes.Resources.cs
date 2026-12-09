using System.Globalization;
using System.Net;
using System.Text.Json;

using DocPro.Publishing;

namespace DocPro.OmekaProbe;

/// <summary>
/// The shape probes. <c>POST api/custom_vocabs</c> and <c>POST api/resource_templates</c> are the
/// two payloads the target admits it guessed at, and this Omeka almost certainly already contains
/// objects of both kinds from the previous project — so reading one back answers, for free and
/// without writing, what the write shape has to look like.
/// </summary>
internal sealed partial class OmekaProbes
{
    private async Task ProbeCustomVocabsAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/custom_vocabs", cancellationToken);
        await DumpAsync("custom-vocabs.json", response, cancellationToken);

        const string assumption = "POST api/custom_vocabs takes { o:label, o:terms: \"a\\nb\\nc\" }";

        if (response.Status == HttpStatusCode.NotFound)
        {
            Add(Verdict.Fail, assumption, "The endpoint is 404 — the CustomVocab module is not installed here. Vocabulary discovery and import cannot work against this instance at all.");
            return;
        }

        if (response.Error is not null || response.Status != HttpStatusCode.OK)
        {
            Add(Verdict.Fail, assumption, response.Error ?? $"Returned {(int)response.Status}.");
            return;
        }

        if (response.FirstElement is not JsonElement sample)
        {
            Add(Verdict.Skip, assumption, "The module is installed but holds no vocabs, so there is nothing to read the shape from. Needs a write to confirm.");
            return;
        }

        Add(Verdict.Info, "Custom vocab representation keys", DescribeKeys(sample));

        if (!sample.TryGetProperty("o:terms", out var termsProperty))
        {
            Add(Verdict.Fail, assumption, $"No o:terms on an existing vocab. Keys are: {DescribeKeys(sample)} — the terms live under one of those instead.");
            return;
        }

        Add(
            termsProperty.ValueKind == JsonValueKind.String ? Verdict.Pass : Verdict.Fail,
            assumption,
            termsProperty.ValueKind == JsonValueKind.String
                ? $"o:terms is a String, as ReadVocabularyTerms assumes. Newline-separated: {termsProperty.GetString()?.Contains('\n', StringComparison.Ordinal) == true}."
                : $"o:terms is {termsProperty.ValueKind}, NOT a newline-joined String. ReadVocabularyTerms accepts both, but confirm which one.");
    }

    private async Task ProbeResourceTemplatesAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/resource_templates?per_page=5", cancellationToken);
        await DumpAsync("resource-templates.json", response, cancellationToken);

        const string assumption = "POST api/resource_templates takes { o:label, o:resource_template_property[], o:title_property }";

        if (response.Error is not null || response.Status != HttpStatusCode.OK)
        {
            Add(Verdict.Fail, assumption, response.Error ?? $"Returned {(int)response.Status}.");
            return;
        }

        if (response.FirstElement is not JsonElement sample)
        {
            Add(Verdict.Skip, assumption, "No templates exist here, so there is nothing to read the shape from. Needs a write to confirm.");
            return;
        }

        Add(Verdict.Info, "Resource template representation keys", DescribeKeys(sample));

        var hasProperties = sample.TryGetProperty("o:resource_template_property", out var templateProperties)
            && templateProperties.ValueKind == JsonValueKind.Array;
        var hasTitleProperty = sample.TryGetProperty("o:title_property", out _);

        if (!hasProperties)
        {
            Add(Verdict.Fail, assumption, $"No o:resource_template_property array. Keys are: {DescribeKeys(sample)}.");
            return;
        }

        if (templateProperties.GetArrayLength() > 0)
        {
            var entry = templateProperties[0];
            var nested = entry.TryGetProperty("o:property", out var propertyRef) ? DescribeKeys(propertyRef) : "(no o:property)";
            Add(Verdict.Info, "Template property entry shape", $"{DescribeKeys(entry)} — o:property: {{ {nested} }}");

            var matchesBuilder = entry.TryGetProperty("o:property", out var builderRef)
                && builderRef.TryGetProperty("o:id", out _)
                && entry.TryGetProperty("o:alternate_label", out _);

            Add(
                matchesBuilder ? Verdict.Pass : Verdict.Warn,
                assumption,
                matchesBuilder
                    ? $"An existing template matches BuildTemplateProperty's shape. o:title_property present: {hasTitleProperty}."
                    : $"An existing template does NOT carry both o:property.o:id and o:alternate_label — BuildTemplateProperty may be sending an incomplete entry. o:title_property present: {hasTitleProperty}.");
        }
        else
        {
            Add(Verdict.Skip, assumption, "The template found has no properties on it — nothing to compare against BuildTemplateProperty.");
        }
    }

    /// <summary>Returns an existing item set id so the dry-run payload can exercise the <c>o:item_set</c> branch.</summary>
    private async Task<string?> ProbeItemSetsAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/item_sets?per_page=1", cancellationToken);
        await DumpAsync("item-set-sample.json", response, cancellationToken);

        if (response.FirstElement is not JsonElement sample)
        {
            Add(Verdict.Skip, "Item set representation", "No item sets on this instance.");
            return null;
        }

        Add(Verdict.Info, "Item set representation keys", DescribeKeys(sample));
        return sample.TryGetProperty("o:id", out var id) ? id.GetRawText() : null;
    }

    /// <summary>
    /// The single most valuable dump: a real, populated item shows the exact JSON-LD that
    /// <c>BuildPayloadBodyAsync</c> is trying to reproduce — value objects, <c>o:item_set</c>
    /// references and the <c>o:media</c> array that §11 pitfall 7 is about.
    /// </summary>
    private async Task<string?> ProbeItemsAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync("api/items?per_page=1", cancellationToken);
        await DumpAsync("item-sample.json", response, cancellationToken);

        if (response.Error is not null || response.Status != HttpStatusCode.OK)
        {
            Add(Verdict.Fail, "Item representation is readable", response.Error ?? $"Returned {(int)response.Status}.");
            return null;
        }

        if (response.FirstElement is not JsonElement item)
        {
            Add(Verdict.Skip, "Item representation", "No items on this instance — the payload shape cannot be compared against reality.");
            return null;
        }

        Add(Verdict.Info, "Item representation keys", DescribeKeys(item));

        InspectValueObjects(item);

        if (item.TryGetProperty("o:item_set", out var itemSets) && itemSets.ValueKind == JsonValueKind.Array && itemSets.GetArrayLength() > 0)
        {
            Add(Verdict.Info, "o:item_set entry shape", DescribeKeys(itemSets[0]));
            if (itemSets[0].TryGetProperty("o:id", out var itemSetId))
                liveItemSetIdKind = itemSetId.ValueKind;
        }

        if (!item.TryGetProperty("o:media", out var media) || media.ValueKind != JsonValueKind.Array)
        {
            Add(Verdict.Warn, "o:media is an array of { o:id } references (TryReadExistingMediaAsync)", "The sampled item has no o:media array at all — try an item you know has files.");
            return null;
        }

        if (media.GetArrayLength() == 0)
        {
            Add(Verdict.Skip, "o:media is an array of { o:id } references", "The sampled item has no attached media. Re-run with an item that does to check UpdateAsync's read-back.");
            return null;
        }

        var firstMedia = media[0];
        var hasId = firstMedia.TryGetProperty("o:id", out var mediaId);
        Add(
            hasId ? Verdict.Pass : Verdict.Fail,
            "o:media is an array of { o:id } references (TryReadExistingMediaAsync)",
            hasId
                ? string.Create(CultureInfo.InvariantCulture, $"{media.GetArrayLength()} media, entry keys: {DescribeKeys(firstMedia)}, o:id is {mediaId.ValueKind} (the target clones it to preserve exactly this type).")
                : $"Entries have no o:id: {DescribeKeys(firstMedia)}. TryReadExistingMediaAsync filters those out, so UpdateAsync would send an empty media list — the pitfall-7 mitigation would not fire.");

        return hasId ? mediaId.GetRawText() : null;
    }

    /// <summary>
    /// Walks the item's property values — the things <c>BuildFieldValueObjects</c> generates. A
    /// property term is a key with a colon in it that is neither Omeka's own <c>o:</c> namespace
    /// nor a JSON-LD <c>@</c> keyword.
    /// </summary>
    private void InspectValueObjects(JsonElement item)
    {
        var valueTypes = new SortedSet<string>(StringComparer.Ordinal);
        JsonElement? sampleValue = null;

        foreach (var member in item.EnumerateObject())
        {
            if (!member.Name.Contains(':', StringComparison.Ordinal)
                || member.Name.StartsWith("o:", StringComparison.Ordinal)
                || member.Name.StartsWith('@')
                || member.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var value in member.Value.EnumerateArray())
            {
                sampleValue ??= value;
                if (value.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
                    valueTypes.Add(type.GetString()!);
            }
        }

        if (sampleValue is not JsonElement value0)
        {
            Add(Verdict.Skip, "Value objects carry type + property_id", "The sampled item has no property values on it.");
            return;
        }

        var hasType = value0.TryGetProperty("type", out _);
        var hasPropertyId = value0.TryGetProperty("property_id", out var propertyId);
        if (hasPropertyId)
            livePropertyIdKind = propertyId.ValueKind;

        var hasExpected = hasType && hasPropertyId;
        Add(
            hasExpected ? Verdict.Pass : Verdict.Fail,
            "Value objects carry type + property_id (BuildFieldValueObjects)",
            $"Keys: {DescribeKeys(value0)}. Value types in use on this item: {(valueTypes.Count > 0 ? string.Join(", ", valueTypes) : "none")}.");
    }

    /// <summary>
    /// Does the payload send ids as the same JSON type the live instance uses?
    /// <para>
    /// <c>dcterms:title</c> gets a real <see cref="int"/> from <c>TryResolvePropertyIdAsync</c>,
    /// but every mapped field carries <c>DocumentPublishingFieldValue.TargetPropertyId</c>, which is
    /// a <see cref="string"/> and serialises as one — so a single payload can contain both
    /// <c>"property_id": 1</c> and <c>"property_id": "2"</c>. The same applies to
    /// <c>o:item_set</c>'s <c>o:id</c>. Whether Omeka's PHP coerces the string is precisely the kind
    /// of thing that must not be assumed: the target itself refuses to make that assumption for
    /// media ids in <c>TryReadExistingMediaAsync</c>.
    /// </para>
    /// </summary>
    private void ComparePayloadIdTypes(string payloadJson)
    {
        JsonElement payload;
        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            payload = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        var propertyIdKinds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var member in payload.EnumerateObject())
        {
            if (member.Value.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var value in member.Value.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("property_id", out var propertyId))
                    propertyIdKinds.Add(propertyId.ValueKind.ToString());
            }
        }

        if (propertyIdKinds.Count > 0)
        {
            var live = livePropertyIdKind?.ToString() ?? "unknown (no item to compare against)";
            var consistent = propertyIdKinds.Count == 1 && (livePropertyIdKind is null || string.Equals(propertyIdKinds.Min, live, StringComparison.Ordinal));

            Add(
                consistent ? Verdict.Pass : Verdict.Fail,
                "Generated property_id matches the type this instance uses",
                consistent
                    ? $"Payload sends {propertyIdKinds.Min}, the live item uses {live}."
                    : $"Payload sends {string.Join(" AND ", propertyIdKinds)} in the SAME request, while the live item uses {live}. dcterms:title is resolved as an int; mapped fields carry TargetPropertyId, which is a string. Confirm Omeka coerces it, or normalise the type in BuildFieldValueObjects.");
        }

        if (payload.TryGetProperty("o:item_set", out var itemSets)
            && itemSets.ValueKind == JsonValueKind.Array
            && itemSets.GetArrayLength() > 0
            && itemSets[0].TryGetProperty("o:id", out var generatedId))
        {
            var matches = liveItemSetIdKind is null || generatedId.ValueKind == liveItemSetIdKind;
            Add(
                matches ? Verdict.Pass : Verdict.Fail,
                "Generated o:item_set o:id matches the type this instance uses",
                $"Payload sends {generatedId.ValueKind}, the live item uses {liveItemSetIdKind?.ToString() ?? "unknown"}. The value comes from ExternalItemSetId, which is stored as a string.");
        }
    }

    private async Task ProbeMediaAsync(string? mediaId, CancellationToken cancellationToken)
    {
        if (mediaId is null)
            return;

        var response = await GetAsync($"api/media/{mediaId}", cancellationToken);
        await DumpAsync("media-sample.json", response, cancellationToken);

        if (response.Json is not JsonElement media || media.ValueKind != JsonValueKind.Object)
        {
            Add(Verdict.Skip, "Media representation", $"GET api/media/{mediaId} returned {(int)response.Status}.");
            return;
        }

        var ingester = media.TryGetProperty("o:ingester", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : "(none)";
        var source = media.TryGetProperty("o:source", out var sourceValue) && sourceValue.ValueKind == JsonValueKind.String ? sourceValue.GetString() : "(none)";

        Add(Verdict.Info, "Media representation keys", $"{DescribeKeys(media)} — o:ingester '{ingester}', o:source '{source}'.");
    }

    /// <summary>
    /// Runs the real payload builder against real property ids from this instance. Read-only:
    /// <c>BuildDryRunPreviewAsync</c> only ever GETs <c>api/properties</c>, it never sends the
    /// payload it returns.
    /// </summary>
    private async Task ProbeDryRunPayloadAsync(IReadOnlyList<PublishingPropertyOption> options, string? itemSetId, CancellationToken cancellationToken)
    {
        if (options.Count == 0)
        {
            Add(Verdict.Skip, "BuildDryRunPreviewAsync produces a payload", "No properties were resolved, so there is nothing to map onto.");
            return;
        }

        var byTerm = new Dictionary<string, PublishingPropertyOption>(StringComparer.Ordinal);
        foreach (var option in options)
            byTerm.TryAdd(option.Term, option);

        var fieldValues = new List<DocumentPublishingFieldValue>();

        if (byTerm.TryGetValue("dcterms:description", out var description))
        {
            fieldValues.Add(new DocumentPublishingFieldValue(
                description.Term, description.PropertyId, "Literal", null, "el", JoinMultipleValues: false, ["Δοκιμαστική περιγραφή από το probe"]));
        }

        if (byTerm.TryGetValue("dcterms:subject", out var subject))
        {
            // Two values, unjoined — exercises the repeat-vs-join branch.
            fieldValues.Add(new DocumentPublishingFieldValue(
                subject.Term, subject.PropertyId, "Literal", null, "el", JoinMultipleValues: false, ["Πρώτο θέμα", "Δεύτερο θέμα"]));
        }

        if (byTerm.TryGetValue("dcterms:relation", out var relation))
        {
            fieldValues.Add(new DocumentPublishingFieldValue(
                relation.Term, relation.PropertyId, "Uri", null, null, JoinMultipleValues: false, ["https://example.org/probe"]));
        }

        var snapshot = new DocumentPublishingSnapshot(
            "DocPro probe — dry run only, never sent",
            itemSetId is null ? [] : [itemSetId],
            fieldValues);

        DryRunPreviewResult preview;
        try
        {
            preview = await target.BuildDryRunPreviewAsync(snapshot, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(Verdict.Fail, "BuildDryRunPreviewAsync produces a payload", Redactor.Redact(ex.Message));
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "dry-run-payload.json"), preview.PayloadJson, cancellationToken);
        ComparePayloadIdTypes(preview.PayloadJson);

        var hasTitle = preview.PayloadJson.Contains("dcterms:title", StringComparison.Ordinal);
        Add(
            hasTitle && preview.Warnings.Count == 0 ? Verdict.Pass : Verdict.Warn,
            "BuildDryRunPreviewAsync produces a payload",
            string.Create(CultureInfo.InvariantCulture,
                $"{fieldValues.Count} mapped field(s), {preview.Warnings.Count} warning(s){(preview.Warnings.Count > 0 ? ": " + string.Join(" | ", preview.Warnings) : string.Empty)}. Written to dry-run-payload.json — diff it against item-sample.json."));
    }
}
