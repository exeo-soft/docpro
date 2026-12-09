using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class VocabularyConfiguration : IEntityTypeConfiguration<Vocabulary>
{
    public void Configure(EntityTypeBuilder<Vocabulary> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName);

        builder.Property(v => v.Name).HasMaxLength(200);
        builder.Property(v => v.NameEn).HasMaxLength(200);
        builder.Ignore(v => v.DisplayName);
        builder.Property(v => v.ExternalId).HasMaxLength(100);

        builder.HasMany(v => v.Terms)
            .WithOne()
            .HasForeignKey(nameof(VocabularyTerm.VocabularyId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
