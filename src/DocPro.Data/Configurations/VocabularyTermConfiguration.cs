using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class VocabularyTermConfiguration : IEntityTypeConfiguration<VocabularyTerm>
{
    public void Configure(EntityTypeBuilder<VocabularyTerm> builder)
    {
        builder.IsProjectScoped();

        builder.Property(t => t.Code).HasMaxLength(VocabularyTermCode.MaxLength);
        builder.Property(t => t.ValueEl).HasMaxLength(500);
        builder.Property(t => t.ValueEn).HasMaxLength(500);
        builder.Ignore(t => t.Label);

        // Records store the code, so two terms sharing one would make a stored choice ambiguous.
        builder.HasIndex(ProjectScoping.PropertyName, nameof(VocabularyTerm.VocabularyId), nameof(VocabularyTerm.Code)).IsUnique();
        builder.Property(t => t.ExternalId).HasMaxLength(100);
    }
}
