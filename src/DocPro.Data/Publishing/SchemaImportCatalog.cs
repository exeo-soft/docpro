namespace DocPro.Data.Publishing;

/// <summary>
/// Everything the target offers, marked against what is already imported, plus the selection the
/// screen starts from: what is imported now, and every required field. Nothing is stored about
/// earlier choices — they are read back from what the last import linked.
/// </summary>
public sealed record SchemaImportCatalog(
    IReadOnlyList<SchemaImportItemSetChoice> ItemSets,
    IReadOnlyList<SchemaImportVocabularyChoice> Vocabularies,
    IReadOnlyList<SchemaImportTemplateChoice> Templates,
    SchemaImportSelection DefaultSelection);
