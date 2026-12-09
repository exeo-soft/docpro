using DocPro.DynamicForms;
using DocPro.Publishing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Publishing;

public sealed class FieldMappingService(IDbContextFactory<DocProDbContext> dbFactory) : IFieldMappingService
{
    public async Task<PublishingMapping?> GetAsync(string sourceKey, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.PublishingMappings.AsNoTracking().SingleOrDefaultAsync(m => m.SourceKey == sourceKey, cancellationToken);
    }

    public async Task SetAsync(
        string sourceKey,
        PublishingPropertyOption targetProperty,
        PublishingValueType valueType,
        string? customVocabId,
        string? language,
        MultiValueStrategy multiValueStrategy,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var mapping = await db.PublishingMappings.SingleOrDefaultAsync(m => m.SourceKey == sourceKey, cancellationToken);
        if (mapping is null)
        {
            mapping = new PublishingMapping { SourceKey = sourceKey, TargetTerm = targetProperty.Term, TargetPropertyId = targetProperty.PropertyId };
            db.PublishingMappings.Add(mapping);
        }

        mapping.TargetTerm = targetProperty.Term;
        mapping.TargetPropertyId = targetProperty.PropertyId;
        mapping.ValueType = valueType;
        mapping.CustomVocabId = customVocabId;
        mapping.Language = language;
        mapping.MultiValueStrategy = multiValueStrategy;

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ClearAsync(string sourceKey, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var mapping = await db.PublishingMappings.SingleOrDefaultAsync(m => m.SourceKey == sourceKey, cancellationToken);
        if (mapping is null)
            return;

        db.PublishingMappings.Remove(mapping);
        await db.SaveChangesAsync(cancellationToken);
    }
}
