namespace DocPro.Data.Cataloguing;

/// <summary>Every field is an optional filter — leave null to not filter on it.</summary>
public sealed record DocumentSearchCriteria(
    string? TitleContains,
    int? CategoryId,
    int? DocumentTypeId,
    DocumentStatus? Status,
    int? SubCategoryId = null,
    DateOnly? DocumentationDate = null,
    // A calendar day in the server's local time — the zone the list displays its times in.
    DateOnly? ModifiedOn = null);
