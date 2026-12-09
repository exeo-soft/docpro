using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class FieldDefinitionConfiguration : IEntityTypeConfiguration<FieldDefinition>
{
    public void Configure(EntityTypeBuilder<FieldDefinition> builder)
    {
        builder.IsProjectScoped();

        builder.Property(f => f.Key).HasMaxLength(100);
        builder.Property(f => f.LabelEl).HasMaxLength(200);
        builder.Property(f => f.LabelEn).HasMaxLength(200);
        builder.Property(f => f.GroupName).HasMaxLength(100);
        builder.Property(f => f.GroupNameEn).HasMaxLength(100);

        builder.Property(f => f.ColumnSpan).HasDefaultValue(FieldDefinition.DefaultColumnSpan);

        // The renderer turns this straight into a CSS grid span, so a value outside the range
        // would silently add implicit columns and skew every other field on the row. The admin UI
        // only offers 1..4; this is the guarantee for anything that writes the table directly.
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_FieldDefinitions_ColumnSpan",
            $"\"ColumnSpan\" BETWEEN 1 AND {FieldDefinition.MaxColumnSpan}"));

        // Not unique at the database level: the same Key legitimately repeats across template
        // versions (a Draft clones its fields forward from the latest Published one). Uniqueness
        // "ever used" is enforced by FormTemplateService, which can see IsDeprecated/history.
        builder.HasIndex(ProjectScoping.PropertyName, nameof(FieldDefinition.Key));

        // VocabularyConfiguration sorts after this one in ApplyConfigurationsFromAssembly's
        // type-name order, so Vocabulary's own shadow ProjectId hasn't been added yet.
        builder.EnsureProjectIdShadowProperty<Vocabulary>();

        builder.HasOne<Vocabulary>()
            .WithMany()
            .HasForeignKey(nameof(FieldDefinition.VocabularyId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Vocabulary.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
