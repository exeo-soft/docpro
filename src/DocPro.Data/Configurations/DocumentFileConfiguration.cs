using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class DocumentFileConfiguration : IEntityTypeConfiguration<DocumentFile>
{
    public void Configure(EntityTypeBuilder<DocumentFile> builder)
    {
        builder.IsProjectScoped();

        builder.Property(f => f.StorageProvider).HasMaxLength(50);
        builder.Property(f => f.RelativePath).HasMaxLength(1000);
        builder.Property(f => f.FileName).HasMaxLength(260);
        builder.Property(f => f.MimeType).HasMaxLength(100);
        builder.Property(f => f.Checksum).HasMaxLength(100);
        builder.Property(f => f.ExternalMediaId).HasMaxLength(100);

        builder.HasOne<Document>()
            .WithMany(d => d.Files)
            .HasForeignKey(nameof(DocumentFile.DocumentId), ProjectScoping.PropertyName)
            .HasPrincipalKey(nameof(Document.Id), ProjectScoping.PropertyName)
            .OnDelete(DeleteBehavior.Cascade);

        // Built-in immutable PostgreSQL md5 hash over normalized path so the partial unique index
        // stays small even for long multi-byte UTF-8 Greek paths and matches case/trailing-space
        // normalization consistently without needing extra extensions.
        builder.Property<string>("RelativePathHash")
            .HasMaxLength(32)
            .HasComputedColumnSql("md5(upper(rtrim(\"RelativePath\")))", stored: true);

        // One active claim per scan per project. Released scans (from soft-deleted documents) drop
        // out of the partial unique index and can be claimed again.
        builder.HasIndex(ProjectScoping.PropertyName, "RelativePathHash")
            .IsUnique()
            .HasDatabaseName("IX_DocumentFiles_ProjectId_RelativePathHash")
            .HasFilter("\"IsReleased\" = false");

        builder.HasIndex(ProjectScoping.PropertyName)
            .HasDatabaseName("IX_DocumentFiles_ProjectId");
    }
}
