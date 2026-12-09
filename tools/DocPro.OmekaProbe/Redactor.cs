using System.Text.RegularExpressions;

namespace DocPro.OmekaProbe;

internal static partial class Redactor
{
    /// <summary>
    /// Omeka takes credentials as query-string parameters, so any URL that reaches the console —
    /// or a log, or a pasted bug report — carries the secret with it unless it is scrubbed first.
    /// </summary>
    public static string Redact(string? text) =>
        text is null ? string.Empty : KeyCredential().Replace(text, "key_credential=***");

    [GeneratedRegex("key_credential=[^&\\s\"'>]*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex KeyCredential();
}
