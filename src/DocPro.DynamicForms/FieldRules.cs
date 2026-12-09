using System.Text.Json;
using System.Text.RegularExpressions;

namespace DocPro.DynamicForms;

/// <summary>
/// The constraints an admin wrote into <see cref="FieldDefinition.ValidationJson"/>, parsed once
/// when the schema is built instead of on every pass over the form.
/// <para>
/// The keywords are JSON Schema's (<c>maxLength</c>, <c>minimum</c>, <c>maximum</c>,
/// <c>pattern</c>) rather than invented ones: the admin types this by hand into a text box, and a
/// vocabulary they can look up beats one only this file knows.
/// </para>
/// </summary>
public sealed record FieldRules
{
    /// <summary>No constraint at all — what a field without validation, or with unusable
    /// validation, is worth.</summary>
    public static readonly FieldRules None = new();

    private static readonly JsonSerializerOptions ParseOptions = new(JsonSerializerDefaults.Web);

    public int? MaxLength { get; init; }

    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }

    /// <summary>
    /// A regular expression the value has to match. Guaranteed to compile — <see cref="Parse"/>
    /// throws away one that does not — but deliberately kept as the admin's own text rather than a
    /// compiled <see cref="Regex"/>, so that whoever runs it can decide on a match timeout. An
    /// admin-supplied pattern is untrusted input as far as runtime is concerned.
    /// </summary>
    public string? Pattern { get; init; }

    /// <summary>
    /// Never throws. The JSON is hand-written and the field it belongs to may already have
    /// hundreds of records behind it: one bad rule has to mean "no rule", not a screen that
    /// refuses to open. Values that cannot constrain anything — a non-positive length, a blank
    /// pattern, a pattern the regex engine rejects — are dropped the same way.
    /// </summary>
    public static FieldRules Parse(string? validationJson)
    {
        if (string.IsNullOrWhiteSpace(validationJson))
        {
            return None;
        }

        RuleDocument? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<RuleDocument>(validationJson, ParseOptions);
        }
        catch (JsonException)
        {
            return None;
        }

        return parsed is null
            ? None
            : new FieldRules
        {
            MaxLength = parsed.MaxLength > 0 ? parsed.MaxLength : null,
            Minimum = parsed.Minimum,
            Maximum = parsed.Maximum,
            Pattern = UsablePattern(parsed.Pattern),
        };
    }

    private static string? UsablePattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            // A timeout only because constructing a Regex without one is flagged: nothing is
            // matched here, the constructor is the syntax check. The timeout that matters is the
            // one whoever runs the pattern chooses — see the remark on Pattern.
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return null;
        }

        return pattern;
    }

    /// <summary>The wire shape, separate so the public record can drop what it cannot use.</summary>
    private sealed record RuleDocument(int? MaxLength, decimal? Minimum, decimal? Maximum, string? Pattern);
}
