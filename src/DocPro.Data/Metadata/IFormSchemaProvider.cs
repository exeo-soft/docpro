using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// Assembles the <see cref="FormSchema"/> of one record's entry form out of the three things that
/// decide it: the template version the record is pinned to, the admin's layout of the built-in
/// fields, and the vocabularies its select fields draw on.
/// <para>
/// This is the seam between form design and cataloguing. Downstream of here nothing sees a
/// <see cref="FormTemplate"/> or a <see cref="FieldDefinition"/> — a mutable row owned by the
/// template designer — only the frozen description of what this record's form is.
/// </para>
/// </summary>
public interface IFormSchemaProvider
{
    /// <summary>
    /// The schema an existing record is edited against. Null when the pinned template version no
    /// longer exists, which nothing in the database prevents: <c>Document.TemplateVersionId</c>
    /// carries no foreign key.
    /// </summary>
    Task<FormSchema?> GetAsync(int templateVersionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The schema a new record would be created against — the latest published version of the
    /// document type's own form, or of the instance-wide form when the type has none yet (always,
    /// before the first schema import). Null when nothing has been published at all, which is a
    /// setup the entry screen has to explain rather than crash on.
    /// </summary>
    Task<FormSchema?> GetForNewRecordAsync(int? documentTypeId = null, CancellationToken cancellationToken = default);
}
