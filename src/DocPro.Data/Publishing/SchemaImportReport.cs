namespace DocPro.Data.Publishing;

/// <summary>
/// The outcome of a schema import preview or apply (PLAN.md §6.5). A preview and the apply that
/// follows it produce the same report, as long as neither side changed in between — the apply
/// re-reads the target rather than trusting the preview.
/// </summary>
/// <param name="Categories">Item sets, whether they end up as a Category or a SubCategory.</param>
/// <param name="TemplateVersionsCreated">
/// The document types that get a new published form version. A type whose imported shape is
/// unchanged gets none, so re-running an import with nothing new is a no-op.
/// </param>
/// <param name="FieldsImported">Fields across all the new versions that come from the target — local extras are not counted.</param>
/// <param name="MappingsWritten">Field-to-property mappings created or changed.</param>
/// <param name="LocalSchemaDocuments">
/// Records pinned to a form the target never defined. The outbox worker skips these
/// (<see cref="Cataloguing.SyncState.NotPublishable"/>) until they move onto an imported form.
/// </param>
/// <param name="LocalSchemaDocumentsAlreadyPublished">
/// Of <paramref name="LocalSchemaDocuments"/>, the ones that already have an item in the target.
/// Those items are left alone, but no further edit will reach them.
/// </param>
public sealed record SchemaImportReport(
    bool Success,
    string? ErrorMessage,
    SchemaImportChanges Categories,
    SchemaImportChanges Vocabularies,
    SchemaImportChanges DocumentTypes,
    IReadOnlyList<string> TemplateVersionsCreated,
    int FieldsImported,
    int MappingsWritten,
    int LocalSchemaDocuments,
    int LocalSchemaDocumentsAlreadyPublished,
    IReadOnlyList<string> Warnings)
{
    public static SchemaImportReport Failed(string errorMessage) => new(
        Success: false,
        errorMessage,
        SchemaImportChanges.None,
        SchemaImportChanges.None,
        SchemaImportChanges.None,
        TemplateVersionsCreated: [],
        FieldsImported: 0,
        MappingsWritten: 0,
        LocalSchemaDocuments: 0,
        LocalSchemaDocumentsAlreadyPublished: 0,
        Warnings: []);

    public bool HasChanges =>
        Categories.HasChanges ||
        Vocabularies.HasChanges ||
        DocumentTypes.HasChanges ||
        TemplateVersionsCreated.Count > 0 ||
        MappingsWritten > 0;
}
