using DocPro.Data.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class InstanceSettingConfiguration : IEntityTypeConfiguration<InstanceSetting>
{
    public void Configure(EntityTypeBuilder<InstanceSetting> builder)
    {
        builder.HasKey(s => new { s.Section, s.Key });

        builder.Property(s => s.Section).HasMaxLength(100);
        builder.Property(s => s.Key).HasMaxLength(100);
    }
}
