using System.Globalization;

namespace DocPro.DynamicForms;

/// <summary>
/// Picks the Greek or the English form of an admin-entered text (a field label, a vocabulary term,
/// a category name) by the current UI culture. Greek is mandatory and the default; an English form
/// left empty falls back to the Greek one, so a half-translated schema still renders every label.
/// </summary>
public static class LocalizedText
{
    public static bool IsEnglish =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "en", StringComparison.Ordinal);

    public static string Pick(string greek, string? english) =>
        IsEnglish && !string.IsNullOrWhiteSpace(english) ? english : greek;

    public static string? PickOptional(string? greek, string? english) =>
        IsEnglish && !string.IsNullOrWhiteSpace(english) ? english : greek;
}
