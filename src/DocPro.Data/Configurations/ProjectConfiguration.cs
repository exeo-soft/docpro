using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.NameEn).HasMaxLength(200);
        builder.Ignore(p => p.DisplayName);
        builder.Property(p => p.Slug).HasMaxLength(100);
        builder.Property(p => p.CreatedBy).HasMaxLength(200);

        builder.HasIndex(p => p.Slug).IsUnique();
    }
}
