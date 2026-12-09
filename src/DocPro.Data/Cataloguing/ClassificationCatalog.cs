namespace DocPro.Data.Cataloguing;

/// <summary>
/// The classifications an instance actually offers, built once from the lookup tables the screen
/// has already loaded. It is what turns three ids the user picked into a
/// <see cref="DocumentClassification"/> that exists.
/// <para>
/// The rule it owns — a sub-category belongs to exactly one category, so changing the category
/// drops a sub-category that no longer fits — used to live only in the entry screen's
/// <c>RefreshAvailableSubCategories</c>, where nothing but the screen could reach it. Paste, the
/// defaults for a new record and the screen's own combo boxes all need it, and all three had their
/// own partial copy.
/// </para>
/// </summary>
public sealed class ClassificationCatalog(IReadOnlyList<Category> categories, IReadOnlyList<DocumentType> documentTypes)
{
    /// <summary>
    /// No category or no document type a new record could take means nothing can be catalogued at
    /// all — every record needs one of each. Retired rows (PLAN.md §6.5) do not count: they are only
    /// kept for the records that already use them. Callers check this before <see cref="Default"/>,
    /// which has nothing to return.
    /// </summary>
    public bool IsEmpty => !categories.Any(c => !c.IsRetired) || !documentTypes.Any(t => !t.IsRetired);

    public IReadOnlyList<Category> Categories => categories;

    public IReadOnlyList<DocumentType> DocumentTypes => documentTypes;

    /// <summary>
    /// The categories the combo box offers: every live one, plus the record's own if the schema
    /// import has since retired it — an old record must still show what it is filed under, but no
    /// new record can pick it.
    /// </summary>
    public IReadOnlyList<Category> SelectableCategories(int? currentCategoryId) =>
        [.. categories.Where(c => !c.IsRetired || c.Id == currentCategoryId)];

    /// <summary>The document-type counterpart of <see cref="SelectableCategories"/>.</summary>
    public IReadOnlyList<DocumentType> SelectableDocumentTypes(int? currentDocumentTypeId) =>
        [.. documentTypes.Where(t => !t.IsRetired || t.Id == currentDocumentTypeId)];

    /// <summary>The sub-categories a category offers, in display order: the live ones, plus
    /// <paramref name="currentSubCategoryId"/> if it is retired. Empty for a category that has none,
    /// and for an id no category has.</summary>
    public IReadOnlyList<SubCategory> SubCategoriesOf(int categoryId, int? currentSubCategoryId = null) =>
        [.. AllSubCategoriesOf(categoryId).Where(s => !s.IsRetired || s.Id == currentSubCategoryId)];

    /// <summary>
    /// Normalises a picked combination. A sub-category that does not belong to the category is
    /// dropped rather than rejected: the user changed the category, and the sub-category they had
    /// is simply not one of the choices any more — that is a normal edit, not an error.
    /// <para>
    /// The category and the document type are passed through as given. They are foreign keys, and
    /// the database is the thing that enforces them.
    /// </para>
    /// </summary>
    public DocumentClassification Create(int categoryId, int? subCategoryId, int documentTypeId)
    {
        // Against every sub-category, retired ones included: re-typing an old record must not
        // quietly strip a sub-category it was filed under before the import retired it.
        var belongs = subCategoryId is int id && AllSubCategoriesOf(categoryId).Any(s => s.Id == id);
        return new DocumentClassification(categoryId, belongs ? subCategoryId : null, documentTypeId);
    }

    /// <summary>
    /// What a new record starts out classified as: whatever the cataloguer used last, and the first
    /// choice alphabetically for anything that leaves them. Cataloguing runs in batches of the same
    /// kind of paper, so carrying the last record's answers forward is most of the data entry.
    /// </summary>
    /// <exception cref="InvalidOperationException">The instance has no categories or no document
    /// types — see <see cref="IsEmpty"/>.</exception>
    public DocumentClassification Default(DocumentClassification? previous)
    {
        if (IsEmpty)
        {
            throw new InvalidOperationException("Δεν υπάρχουν κατηγορίες ή τύποι τεκμηρίων για να ταξινομηθεί μια καταχώρηση.");
        }

        var liveCategories = SelectableCategories(currentCategoryId: null);
        var categoryId = previous is not null && liveCategories.Any(c => c.Id == previous.CategoryId)
            ? previous.CategoryId
            : liveCategories.OrderBy(c => c.Name, StringComparer.CurrentCulture).First().Id;

        var liveTypes = SelectableDocumentTypes(currentDocumentTypeId: null);
        var documentTypeId = previous is not null && liveTypes.Any(t => t.Id == previous.DocumentTypeId)
            ? previous.DocumentTypeId
            : liveTypes.OrderBy(t => t.Name, StringComparer.CurrentCulture).First().Id;

        // Create keeps a retired sub-category (see there); a new record must not start on one.
        var subCategoryId = previous?.SubCategoryId is int sub && SubCategoriesOf(categoryId).Any(s => s.Id == sub)
            ? sub
            : (int?)null;

        return Create(categoryId, subCategoryId, documentTypeId);
    }

    private IEnumerable<SubCategory> AllSubCategoriesOf(int categoryId) =>
        categories.FirstOrDefault(c => c.Id == categoryId) is { } category
            ? category.SubCategories.OrderBy(s => s.Name, StringComparer.CurrentCulture)
            : [];
}
