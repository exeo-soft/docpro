namespace DocPro.Data.Publishing;

/// <summary>
/// A custom vocab the admin can import as a vocabulary. One a checked field draws on is imported
/// regardless — see <see cref="SchemaImportSelection"/>.
/// </summary>
public sealed record SchemaImportVocabularyChoice(string ExternalId, string Name, int TermCount, SchemaImportChoiceState State);
