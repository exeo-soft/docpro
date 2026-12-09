namespace DocPro.Data.Publishing;

/// <summary>A resource template the admin can import as a document type with its own form. <c>dcterms:title</c> is not among <see cref="Fields"/>: it is every record's built-in Title.</summary>
public sealed record SchemaImportTemplateChoice(
    string ExternalId,
    string Label,
    SchemaImportChoiceState State,
    IReadOnlyList<SchemaImportFieldChoice> Fields);
