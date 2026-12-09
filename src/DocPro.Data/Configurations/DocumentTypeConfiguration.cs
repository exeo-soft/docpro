using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class DocumentTypeConfiguration : IEntityTypeConfiguration<DocumentType>
{
    public void Configure(EntityTypeBuilder<DocumentType> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(DocumentType.Id), ProjectScoping.PropertyName);

        builder.Property(t => t.Name).HasMaxLength(200);
        builder.Property(t => t.NameEn).HasMaxLength(200);
        builder.Ignore(t => t.DisplayName);
        builder.Property(t => t.ExternalTemplateId).HasMaxLength(100);
    }
}
