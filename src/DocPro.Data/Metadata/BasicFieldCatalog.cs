using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// The built-in fields of the entry screen, in the order they ship in. The list is code, not data:
/// each key maps to a column of the record and to an editor the entry screen renders by hand, so a
/// key nobody wrote code for would have nothing to show and a key removed from here would leave an
/// orphaned setting behind — which is exactly why an admin can reorder these but never add or
/// delete one.
/// </summary>
public static class BasicFieldCatalog
{
    public const string Title = "Title";
    public const string Category = "Category";
    public const string SubCategory = "SubCategory";
    public const string DocumentType = "DocumentType";
    public const string DocumentationDate = "DocumentationDate";
    public const string ScanningDate = "ScanningDate";
    public const string Language = "Language";

    private static readonly string[] requiredKeys = [Title, Category, DocumentType];

    /// <summary>Every key, in default order — also the order an unconfigured instance renders in.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        [Title, Category, SubCategory, DocumentType, DocumentationDate, ScanningDate, Language];

    public static bool Contains(string key) => Keys.Contains(key, StringComparer.Ordinal);

    /// <summary>A record cannot be created or published without these three.</summary>
    public static bool IsRequired(string key) => requiredKeys.Contains(key, StringComparer.Ordinal);

    /// <summary>
    /// Hiding a required field would leave the operator no way to fill it and every record
    /// permanently unpublishable, so the answer is no rather than a warning after the fact.
    /// </summary>
    public static bool CanHide(string key) => !IsRequired(key);

    /// <summary>
    /// A fresh list every call, because the caller edits what it gets back. Matches what the screen
    /// looked like before the layout became configurable: a full-width title over half-width rows.
    /// </summary>
    public static IReadOnlyList<BasicFieldLayout> CreateDefaults() =>
    [
        .. Keys.Select((key, index) => new BasicFieldLayout
        {
            Key = key,
            DisplayOrder = index,
            ColumnSpan = string.Equals(key, Title, StringComparison.Ordinal)
                ? FieldDefinition.MaxColumnSpan
                : FieldDefinition.DefaultColumnSpan,
            IsVisible = true,
        }),
    ];
}
