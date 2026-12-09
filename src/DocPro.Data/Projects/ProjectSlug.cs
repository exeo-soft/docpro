using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DocPro.Data.Projects;

/// <summary>
/// The URL segment of a project (spec §6.1): lowercase Latin letters and digits in hyphen-separated
/// runs. Suggested from the Greek name by a simple letter-for-letter transliteration — good enough
/// for a default the administrator can edit, not an ELOT 743 implementation.
/// </summary>
public static partial class ProjectSlug
{
    public const int MaxLength = 100;

    private static readonly Dictionary<char, string> Greek = new()
    {
        ['α'] = "a", ['β'] = "v", ['γ'] = "g", ['δ'] = "d", ['ε'] = "e", ['ζ'] = "z", ['η'] = "i", ['θ'] = "th",
        ['ι'] = "i", ['κ'] = "k", ['λ'] = "l", ['μ'] = "m", ['ν'] = "n", ['ξ'] = "x", ['ο'] = "o", ['π'] = "p",
        ['ρ'] = "r", ['σ'] = "s", ['ς'] = "s", ['τ'] = "t", ['υ'] = "y", ['φ'] = "f", ['χ'] = "ch", ['ψ'] = "ps",
        ['ω'] = "o",
    };

    public static bool IsValid(string? slug) =>
        slug is { Length: > 0 and <= MaxLength } && ValidSlug().IsMatch(slug);

    /// <summary>A valid slug for <paramref name="name"/>, or empty when nothing in it survives transliteration.</summary>
    public static string Suggest(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // FormD splits accented letters into letter + combining mark, so "ή" becomes "η" + U+0301
        // and the mark can simply be dropped.
        var decomposed = name.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var latin = new StringBuilder(decomposed.Length);

        for (var i = 0; i < decomposed.Length; i++)
        {
            var c = decomposed[i];
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            // "ου" is one sound, written "ou"; letter by letter it would come out "oy".
            if (c == 'ο' && i + 1 < decomposed.Length && decomposed[i + 1] == 'υ')
            {
                latin.Append("ou");
                i++;
                continue;
            }

            latin.Append(c switch
            {
                >= 'a' and <= 'z' or >= '0' and <= '9' => c.ToString(),
                _ when Greek.TryGetValue(c, out var mapped) => mapped,
                _ => "-",
            });
        }

        var slug = NonSlugRun().Replace(latin.ToString(), "-").Trim('-');
        return slug.Length <= MaxLength ? slug : slug[..MaxLength].TrimEnd('-');
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*\\z", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ValidSlug();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NonSlugRun();
}
