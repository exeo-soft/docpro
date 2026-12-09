using System.Globalization;
using System.Net;
using System.Text.Json;

using DocPro.Publishing;

namespace DocPro.OmekaProbe;

/// <summary>
/// The property probes — §11 pitfall 1 (never trust page 1) and pitfall 2 (never hardcode a
/// property id) both live or die here, and both failure modes are silent in production.
/// </summary>
internal sealed partial class OmekaProbes
{
    /// <summary>The page size <c>ListPropertiesAsync</c> asks for, and the value its short-page break test compares against.</summary>
    private const int TargetPageSize = 100;

    private const int MaxPagesToWalk = 200;

    private sealed record PagingObservation(int ObservedPageSize, int TrueTotal, int TargetLoopTotal);

    /// <summary>
    /// The one that matters most. <c>ListPropertiesAsync</c> stops paging as soon as a page comes
    /// back with fewer than 100 entries. If this Omeka caps <c>per_page</c> below 100 — a
    /// deployment-level setting, not a protocol constant — then page 1 is always "short", the loop
    /// exits after one page, and the field-mapping dropdown silently offers a fraction of the
    /// vocabulary. Which is pitfall 1 all over again, one level down.
    /// </summary>
    private async Task<PagingObservation?> ProbePropertyPagingAsync(CancellationToken cancellationToken)
    {
        var first = await GetAsync($"api/properties?page=1&per_page={TargetPageSize}", cancellationToken);
        await DumpAsync("properties-page-1.json", first, cancellationToken);

        if (first.Error is not null || first.Status != HttpStatusCode.OK || first.ArrayLength < 0)
        {
            Add(Verdict.Fail, "api/properties is pageable", first.Error ?? $"Returned {(int)first.Status} / {first.Json?.ValueKind.ToString() ?? "unparseable"}.");
            return null;
        }

        var observedPageSize = first.ArrayLength;
        if (observedPageSize == 0)
        {
            Add(Verdict.Skip, "api/properties is pageable", "The instance reports zero properties, which should be impossible — check the key's permissions.");
            return null;
        }

        var second = await GetAsync($"api/properties?page=2&per_page={TargetPageSize}", cancellationToken);
        var secondLength = Math.Max(second.ArrayLength, 0);

        // Walk to the true end using whatever page size the server actually gives us.
        var trueTotal = observedPageSize;
        var page = 2;
        var lastLength = observedPageSize;
        while (lastLength == observedPageSize && page <= MaxPagesToWalk)
        {
            var next = page == 2 ? second : await GetAsync($"api/properties?page={page}&per_page={TargetPageSize}", cancellationToken);
            lastLength = Math.Max(next.ArrayLength, 0);
            trueTotal += lastLength;
            page++;
        }

        // What the target's own loop would collect: it breaks the moment a page is short of 100.
        var targetLoopTotal = observedPageSize < TargetPageSize ? observedPageSize : trueTotal;

        if (observedPageSize < TargetPageSize && secondLength > 0)
        {
            Add(
                Verdict.Fail,
                "per_page=100 is honoured (ListPropertiesAsync's short-page break)",
                string.Create(CultureInfo.InvariantCulture,
                    $"This instance caps per_page at {observedPageSize}, but page 2 still has {secondLength} entries. ListPropertiesAsync breaks on the first short page, so it would return {targetLoopTotal} of {trueTotal} properties and silently hide the rest from the mapping dropdown."));
        }
        else
        {
            Add(
                Verdict.Pass,
                "per_page=100 is honoured (ListPropertiesAsync's short-page break)",
                string.Create(CultureInfo.InvariantCulture, $"Page size {observedPageSize}, {trueTotal} properties across {page - 1} page(s). The short-page break is safe here."));
        }

        if (page > MaxPagesToWalk)
            Add(Verdict.Warn, "Property count fits the target's 50-page cap", $"Stopped walking at {MaxPagesToWalk} pages — the count above is a floor, not a total.");
        else if (trueTotal > TargetPageSize * 50)
            Add(Verdict.Fail, "Property count fits the target's 50-page cap", string.Create(CultureInfo.InvariantCulture, $"{trueTotal} properties exceeds MaxPropertyPages × PropertyPageSize (5000)."));

        return new PagingObservation(observedPageSize, trueTotal, targetLoopTotal);
    }

    /// <summary>
    /// Is <c>o:term</c> actually there, or is the <c>o:local_name</c> + vocabulary-prefix fallback
    /// the real code path? The target supports both; this says which one is being exercised, and
    /// whether any property resolves to neither (those are dropped from the dropdown entirely).
    /// </summary>
    private async Task ProbePropertyShapeAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync($"api/properties?page=1&per_page={TargetPageSize}", cancellationToken);
        if (response.FirstElement is not JsonElement sample)
            return;

        Add(Verdict.Info, "Property representation keys", DescribeKeys(sample));

        int withTerm = 0, viaFallback = 0, unresolvable = 0;
        foreach (var property in response.Json!.Value.EnumerateArray())
        {
            if (property.TryGetProperty("o:term", out var term) && term.ValueKind == JsonValueKind.String)
                withTerm++;
            else if (TermOf(property) is not null)
                viaFallback++;
            else
                unresolvable++;
        }

        Add(
            unresolvable == 0 ? Verdict.Pass : Verdict.Fail,
            "Every property resolves to a term (TryBuildPropertyOption)",
            string.Create(CultureInfo.InvariantCulture, $"On page 1: {withTerm} carry o:term directly, {viaFallback} need the prefix fallback, {unresolvable} resolve to neither and would be dropped."));

        if (sample.TryGetProperty("o:id", out var id))
        {
            Add(
                id.ValueKind == JsonValueKind.Number ? Verdict.Pass : Verdict.Warn,
                "o:id is a JSON number",
                $"o:id is {id.ValueKind}. The target round-trips it with GetRawText(), which preserves whichever it is — but the payload's property_id inherits this.");
        }
    }

    /// <summary>Runs the real <c>ListPropertiesAsync</c> and checks it against the raw page walk.</summary>
    private async Task<IReadOnlyList<PublishingPropertyOption>> ProbeListPropertiesAsync(PagingObservation? paging, CancellationToken cancellationToken)
    {
        IReadOnlyList<PublishingPropertyOption> options;
        try
        {
            options = await target.ListPropertiesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(Verdict.Fail, "ListPropertiesAsync() completes", Redactor.Redact(ex.Message));
            return [];
        }

        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "list-properties-result.json"),
            JsonSerializer.Serialize(options, PrettyJson),
            cancellationToken);

        if (paging is null)
        {
            Add(Verdict.Info, "ListPropertiesAsync() returns the full vocabulary", string.Create(CultureInfo.InvariantCulture, $"{options.Count} options (no raw count to compare against)."));
            return options;
        }

        Add(
            options.Count == paging.TrueTotal ? Verdict.Pass : Verdict.Fail,
            "ListPropertiesAsync() returns the full vocabulary",
            string.Create(CultureInfo.InvariantCulture, $"{options.Count} options vs {paging.TrueTotal} properties on the server ({paging.TrueTotal - options.Count} missing)."));

        return options;
    }

    /// <summary>
    /// <c>TryResolvePropertyIdAsync</c> takes <c>properties[0]</c> from <c>?term=…</c> and trusts it.
    /// If this Omeka does not support that filter it will answer with the unfiltered first page, and
    /// the target will cheerfully write every title under whatever property happens to sort first —
    /// no error, no warning, wrong data. Exactly the class of bug §11 pitfall 2 is about.
    /// </summary>
    private async Task ProbeTermFilterAsync(IReadOnlyList<PublishingPropertyOption> options, CancellationToken cancellationToken)
    {
        string[] terms = ["dcterms:title", "dcterms:description", "dcterms:subject"];
        var expectedIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in options)
            expectedIds.TryAdd(option.Term, option.PropertyId);

        foreach (var term in terms)
        {
            var response = await GetAsync($"api/properties?term={Uri.EscapeDataString(term)}", cancellationToken);
            if (string.Equals(term, "dcterms:title", StringComparison.Ordinal))
                await DumpAsync("properties-term-filter.json", response, cancellationToken);

            var assumption = $"?term={term} resolves to that exact property";

            if (response.Error is not null || response.Status != HttpStatusCode.OK)
            {
                Add(Verdict.Fail, assumption, response.Error ?? $"Returned {(int)response.Status}.");
                continue;
            }

            if (response.FirstElement is not JsonElement first)
            {
                Add(Verdict.Fail, assumption, string.Equals(term, "dcterms:title", StringComparison.Ordinal)
                    ? "Empty result. BuildPayloadBodyAsync returns null on this, so EVERY publish, update and provision would fail."
                    : "Empty result.");
                continue;
            }

            var actualTerm = TermOf(first);
            var actualId = first.TryGetProperty("o:id", out var id) ? id.GetRawText() : "?";

            if (!string.Equals(actualTerm, term, StringComparison.Ordinal))
            {
                Add(Verdict.Fail, assumption, string.Create(CultureInfo.InvariantCulture,
                    $"The filter was IGNORED — it returned {response.ArrayLength} properties starting with '{actualTerm}' (id {actualId}). The target would use that id as {term}, silently writing to the wrong property."));
                continue;
            }

            var crossCheck = expectedIds.TryGetValue(term, out var listed) && !string.Equals(listed, actualId, StringComparison.Ordinal)
                ? $" — but ListPropertiesAsync reports id {listed} for the same term, which is a contradiction worth chasing"
                : string.Empty;

            Add(
                response.ArrayLength == 1 ? Verdict.Pass : Verdict.Warn,
                assumption,
                string.Create(CultureInfo.InvariantCulture, $"id {actualId}, {response.ArrayLength} result(s){crossCheck}."));
        }
    }
}
