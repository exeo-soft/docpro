using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.IsProjectScoped();
        builder.HasAlternateKey(nameof(Document.Id), ProjectScoping.PropertyName);

        builder.Property(d => d.Title).HasMaxLength(500);
        builder.Property(d => d.Language).HasMaxLength(20);
        builder.Property(d => d.CreatedBy).HasMaxLength(200);
        builder.Property(d => d.ModifiedBy).HasMaxLength(200);

        // Owned columns stored directly on Documents — no join required.
        builder.OwnsOne(d => d.Sync, ConfigureSync);
        builder.Navigation(d => d.Sync).IsRequired();

        var customDataComparer = new ValueComparer<CustomFieldValues>(
            (a, b) => a!.ValueEquals(b),
            v => v.ToJson().GetHashCode(StringComparison.Ordinal),
            v => v.Clone());

        builder.Property(d => d.CustomData).HasConversion(
            v => v.ToJson(),
            v => CustomFieldValues.Parse(v),
            customDataComparer);

        builder.Navigation(d => d.Files).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasQueryFilter(ProjectScoping.SoftDeleteFilterName, d => !d.IsDeleted);

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(nameof(Document.CategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Category.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SubCategory>()
            .WithMany()
            .HasForeignKey(nameof(Document.SubCategoryId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(SubCategory.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.EnsureProjectIdShadowProperty<DocumentType>();
        builder.HasOne<DocumentType>()
            .WithMany()
            .HasForeignKey(nameof(Document.DocumentTypeId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(DocumentType.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureSync(OwnedNavigationBuilder<Document, DocumentSyncStatus> sync)
    {
        sync.Property(s => s.State).HasColumnName("SyncState");
        sync.Property(s => s.ExternalItemId).HasColumnName("ExternalItemId").HasMaxLength(100);
        sync.Property(s => s.LastSyncedPayloadHash).HasColumnName("LastSyncedPayloadHash").HasMaxLength(64);
        sync.Property(s => s.LastSyncedAt).HasColumnName("LastSyncedAt");
        sync.Property(s => s.LastError).HasColumnName("LastSyncError").HasMaxLength(2000);
    }
}
