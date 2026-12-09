using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Category.Id), ProjectScoping.PropertyName);

        builder.Property(c => c.Name).HasMaxLength(200);
        builder.Property(c => c.NameEn).HasMaxLength(200);
        builder.Ignore(c => c.DisplayName);
        builder.Property(c => c.ExternalItemSetId).HasMaxLength(100);

        builder.HasMany(c => c.SubCategories)
            .WithOne()
            .HasForeignKey(nameof(SubCategory.CategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Category.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
