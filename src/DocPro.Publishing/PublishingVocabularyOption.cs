namespace DocPro.Publishing;

/// <summary>
/// One controlled term list the publishing target already has, with the values it offers, so a
/// SingleSelect/MultiSelect field can be bound to it instead of re-typing the terms locally.
/// </summary>
/// <param name="Terms">
/// Empty when the target holds the list in a form that carries no literal values — an Omeka custom
/// vocab can be backed by URIs or by a set of items rather than by text. The vocabulary still shows
/// up so the admin can see it exists; it just has nothing to offer a dropdown.
/// </param>
public sealed record PublishingVocabularyOption(string ExternalId, string Name, IReadOnlyList<string> Terms);
