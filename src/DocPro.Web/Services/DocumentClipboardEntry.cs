using DocPro.Data.Cataloguing;

namespace DocPro.Web.Services;

/// <summary>
/// The fields of one record, copied off the entry screen and waiting to be pasted onto another.
/// A snapshot rather than a <see cref="Document"/>: a record that has not been saved yet copies
/// fine, and the copy must not go on changing as the cataloguer keeps typing into the original.
/// <para>
/// Files are left out. They are the copied record's scans, not part of its description.
/// </para>
/// </summary>
public sealed record DocumentClipboardEntry(
    string Title,
    DocumentClassification Classification,
    DateOnly? DocumentationDate,
    DateOnly? ScanningDate,
    string? Language,
    CustomFieldValues CustomData)
{
    /// <summary>Takes the snapshot. The admin-defined values are cloned; everything else is a
    /// value already.</summary>
    public static DocumentClipboardEntry Capture(Document document) =>
        new(document.Title,
            document.Classification,
            document.DocumentationDate,
            document.ScanningDate,
            document.Language,
            document.CustomData.Clone());

    /// <summary>
    /// Writes the snapshot onto another record. The classification goes through
    /// <paramref name="catalog"/> because the copy may name a sub-category this instance has since
    /// moved or retired.
    /// </summary>
    public void ApplyTo(Document document, ClassificationCatalog catalog)
    {
        document.Rename(Title);
        document.Reclassify(catalog.Create(Classification.CategoryId, Classification.SubCategoryId, Classification.DocumentTypeId));
        document.SetDocumentationDate(DocumentationDate);
        document.SetScanningDate(ScanningDate);
        document.SetLanguage(Language);

        // Keys the target's template version does not know come along untouched and stay invisible
        // on its form — a value catalogued under an older template is still the record's
        // (PLAN.md §5.1).
        document.ReplaceFieldValues(CustomData);
    }
}
