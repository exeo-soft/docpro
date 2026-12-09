using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class SubCategoryConfiguration : IEntityTypeConfiguration<SubCategory>
{
    public void Configure(EntityTypeBuilder<SubCategory> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(SubCategory.Id), ProjectScoping.PropertyName);

        builder.Property(s => s.Name).HasMaxLength(200);
        builder.Property(s => s.NameEn).HasMaxLength(200);
        builder.Ignore(s => s.DisplayName);
        builder.Property(s => s.ExternalItemSetId).HasMaxLength(100);
    }
}
