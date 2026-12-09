using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class FormTemplateConfiguration : IEntityTypeConfiguration<FormTemplate>
{
    public void Configure(EntityTypeBuilder<FormTemplate> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(FormTemplate.Id), ProjectScoping.PropertyName);

        builder.Property(t => t.Name).HasMaxLength(200);
        builder.Property(t => t.SourceTemplateExternalId).HasMaxLength(100);

        // Restrict, not cascade: a template version is what records are pinned to, and a document
        // type is retired rather than deleted once it has any (PLAN.md §6.5).
        builder.HasOne<DocumentType>()
            .WithMany()
            .HasForeignKey(nameof(FormTemplate.DocumentTypeId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(DocumentType.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        // "Latest published / current draft of this type's lineage" is the lookup every form load does.
        builder.HasIndex(ProjectScoping.PropertyName, nameof(FormTemplate.DocumentTypeId), nameof(FormTemplate.State), nameof(FormTemplate.Version));

        builder.HasMany(t => t.Fields)
            .WithOne()
            .HasForeignKey(nameof(FieldDefinition.TemplateId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(FormTemplate.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
