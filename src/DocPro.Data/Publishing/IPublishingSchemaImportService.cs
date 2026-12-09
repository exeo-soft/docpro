namespace DocPro.Data.Publishing;

/// <summary>
/// Imports the parts of the publishing target's schema the admin selects as DocPro's own (PLAN.md
/// §6.5, D12): item sets become categories, custom vocabs become vocabularies, resource templates
/// become document types each with its own form lineage — with only the fields the admin checked
/// plus the ones the target requires — and the field-to-property mappings are filled in on the
/// way. Anything imported before and not selected now is retired, never deleted.
/// <para>
/// The flow is <see cref="LoadAsync"/> (what can be chosen, pre-checked with what is imported),
/// then <see cref="PreviewAsync"/> and <see cref="ApplyAsync"/> with the admin's choice.
/// "Ανανέωση σχήματος" is the same flow again.
/// </para>
/// </summary>
public interface IPublishingSchemaImportService
{
    /// <summary>Reads the target and marks everything it offers against what is imported locally. Writes nothing.</summary>
    Task<SchemaImportCatalogResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Reports what applying <paramref name="selection"/> would change, without writing anything.</summary>
    Task<SchemaImportReport> PreviewAsync(SchemaImportSelection selection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the target afresh and writes the result in one transaction. Fails as a whole — nothing
    /// is written — when publishing is not configured or any part of the schema cannot be read.
    /// Ids in <paramref name="selection"/> the target no longer lists are ignored.
    /// </summary>
    Task<SchemaImportReport> ApplyAsync(SchemaImportSelection selection, CancellationToken cancellationToken = default);
}
