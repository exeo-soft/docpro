namespace DocPro.Data.Cataloguing;

/// <summary>
/// Where a record sits in the catalogue: its category, the optional sub-category underneath it, and
/// its document type.
/// <para>
/// One value rather than three loose ids because the three are only correct together — a
/// sub-category that does not belong to the category is not a partly-right classification, it is a
/// wrong one. <see cref="ClassificationCatalog"/> is what knows which combinations exist; this
/// record only carries one of them around.
/// </para>
/// <para>
/// Deliberately <em>not</em> mapped as a complex property: it is a lens over the three columns the
/// record has always had (<c>CategoryId</c>, <c>SubCategoryId</c>, <c>DocumentTypeId</c>), so
/// introducing it costs no migration and leaves every existing query and foreign key alone.
/// </para>
/// </summary>
public sealed record DocumentClassification(int CategoryId, int? SubCategoryId, int DocumentTypeId);
