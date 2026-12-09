namespace DocPro.Data.Publishing;

/// <summary>
/// What the admin chose to import (PLAN.md §6.5). Anything imported before and left out here is
/// retired, exactly as if the target had stopped listing it.
/// <para>
/// <see cref="TemplateTerms"/> holds the checked templates, each with its checked property terms.
/// The template's required properties are imported whether listed or not, and so is every custom
/// vocab a checked field draws on — a select field without its terms would be empty.
/// </para>
/// </summary>
public sealed record SchemaImportSelection(
    IReadOnlySet<string> ItemSetIds,
    IReadOnlySet<string> VocabularyIds,
    IReadOnlyDictionary<string, IReadOnlySet<string>> TemplateTerms);
