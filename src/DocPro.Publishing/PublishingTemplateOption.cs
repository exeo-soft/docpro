namespace DocPro.Publishing;

/// <summary>
/// One record shape the publishing target already defines — an Omeka resource template — together
/// with the properties it declares. This is the target's own notion of "document type", so it is
/// what a DocumentType links to, and its <see cref="Properties"/> are what the form builder offers
/// for that type rather than the whole vocabulary.
/// </summary>
/// <param name="Properties">
/// In the order the template declares them. Each carries the template's alternate label where the
/// curator set one, so the form builder shows the names they chose rather than the generic
/// vocabulary labels. Filter with <see cref="PublishingPropertyOption.IsDublinCore"/> for a
/// Dublin Core-only form.
/// </param>
public sealed record PublishingTemplateOption(
    string ExternalId,
    string Label,
    IReadOnlyList<PublishingPropertyOption> Properties);
