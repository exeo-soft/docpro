namespace DocPro.Publishing;

/// <summary>The outcome of <see cref="IPublishingTarget.ReadSchemaAsync"/> — either the whole schema or an error, never part of one.</summary>
public sealed record PublishingSchemaReadResult(bool Success, string? ErrorMessage, PublishingSchema? Schema)
{
    public static PublishingSchemaReadResult Succeeded(PublishingSchema schema) => new(Success: true, ErrorMessage: null, schema);

    public static PublishingSchemaReadResult Failed(string errorMessage) => new(Success: false, errorMessage, Schema: null);
}
