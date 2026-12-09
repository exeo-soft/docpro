using System.Globalization;
using System.Text;

namespace DocPro.DynamicForms;

/// <summary>
/// The stable key a record stores when a term is picked. Generated once — from the English value
/// when there is one, otherwise from a transliteration of the Greek — and never regenerated:
/// fixing a typo in either label, or switching the screen's language, must not orphan the records
/// that already chose the term.
/// </summary>
public static class VocabularyTermCode
{
    public const int MaxLength = 50;

    private const string Fallback = "term";

    private static readonly Dictionary<char, string> greekToLatin = new()
    {
        ['α'] = "a", ['β'] = "v", ['γ'] = "g", ['δ'] = "d", ['ε'] = "e", ['ζ'] = "z", ['η'] = "i", ['θ'] = "th",
        ['ι'] = "i", ['κ'] = "k", ['λ'] = "l", ['μ'] = "m", ['ν'] = "n", ['ξ'] = "x", ['ο'] = "o", ['π'] = "p",
        ['ρ'] = "r", ['σ'] = "s", ['ς'] = "s", ['τ'] = "t", ['υ'] = "y", ['φ'] = "f", ['χ'] = "ch", ['ψ'] = "ps",
        ['ω'] = "o",
    };

    /// <param name="takenCodes">The codes already used in the same vocabulary; the result is unique among them.</param>
    public static string Generate(string valueEl, string? valueEn, IEnumerable<string> takenCodes)
    {
        var taken = takenCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stem = Slugify(string.IsNullOrWhiteSpace(valueEn) ? valueEl : valueEn);
        if (stem.Length == 0)
        {
            stem = Fallback;
        }

        var candidate = stem;
        for (var suffix = 2; taken.Contains(candidate); suffix++)
        {
            var tail = "-" + suffix.ToString(CultureInfo.InvariantCulture);
            candidate = stem[..Math.Min(stem.Length, MaxLength - tail.Length)].TrimEnd('-') + tail;
        }

        return candidate;
    }

    /// <summary>Lower-case ASCII letters, digits and single hyphens; Greek is transliterated.</summary>
    public static string Slugify(string text)
    {
        var withoutAccents = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                withoutAccents.Append(char.ToLowerInvariant(c));
            }
        }

        var slug = new StringBuilder(withoutAccents.Length);
        foreach (var c in withoutAccents.ToString())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                slug.Append(c);
            }
            else if (greekToLatin.TryGetValue(c, out var latin))
            {
                slug.Append(latin);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var result = slug.ToString().Trim('-');
        return result.Length <= MaxLength ? result : result[..MaxLength].TrimEnd('-');
    }
}
