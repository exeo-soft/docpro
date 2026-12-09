using DocPro.DynamicForms;
using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>CRUD over <see cref="PublishingMapping"/>, keyed by <see cref="PublishingMapping.SourceKey"/> (PLAN.md §6.4 step 5).</summary>
public interface IFieldMappingService
{
    Task<PublishingMapping?> GetAsync(string sourceKey, CancellationToken cancellationToken = default);

    /// <summary>Creates or replaces the mapping for <paramref name="sourceKey"/>.</summary>
    Task SetAsync(
        string sourceKey,
        PublishingPropertyOption targetProperty,
        PublishingValueType valueType,
        string? customVocabId,
        string? language,
        MultiValueStrategy multiValueStrategy,
        CancellationToken cancellationToken = default);

    /// <summary>Removes the mapping — the field becomes "Μόνο τοπικά" again.</summary>
    Task ClearAsync(string sourceKey, CancellationToken cancellationToken = default);
}
