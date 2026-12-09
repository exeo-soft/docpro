using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class PublishingMappingConfiguration : IEntityTypeConfiguration<PublishingMapping>
{
    public void Configure(EntityTypeBuilder<PublishingMapping> builder)
    {
        builder.IsProjectScoped();

        builder.Property(m => m.SourceKey).HasMaxLength(100);
        builder.Property(m => m.TargetTerm).HasMaxLength(200);
        builder.Property(m => m.TargetPropertyId).HasMaxLength(50);
        builder.Property(m => m.CustomVocabId).HasMaxLength(50);
        builder.Property(m => m.Language).HasMaxLength(10);

        // One mapping per field key — the same key is reused across template versions
        // (PLAN.md §5.1), and so is its mapping.
        builder.HasIndex(ProjectScoping.PropertyName, nameof(PublishingMapping.SourceKey)).IsUnique();
    }
}
