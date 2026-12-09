namespace DocPro.Data.Publishing;

/// <summary>An item set the admin can import as a category.</summary>
public sealed record SchemaImportItemSetChoice(string ExternalId, string Name, SchemaImportChoiceState State);
