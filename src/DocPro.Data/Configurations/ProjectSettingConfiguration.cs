using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ProjectSettingConfiguration : IEntityTypeConfiguration<ProjectSetting>
{
    public void Configure(EntityTypeBuilder<ProjectSetting> builder)
    {
        builder.IsProjectScoped();

        builder.HasKey(ProjectScoping.PropertyName, nameof(ProjectSetting.Section), nameof(ProjectSetting.Key));

        builder.Property(s => s.Section).HasMaxLength(100);
        builder.Property(s => s.Key).HasMaxLength(100);
    }
}
