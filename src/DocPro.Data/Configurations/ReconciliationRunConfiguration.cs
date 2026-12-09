using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DocPro.Data.Configurations;

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.IsProjectScoped();

        builder.Property(r => r.TriggeredBy).HasMaxLength(200);
        builder.Property(r => r.Findings).HasMaxLength(8000);

        // The only query this table serves is "the latest run", from the admin page and from the
        // worker deciding whether tonight's pass is due. Ascending is enough — SQL Server reads an
        // index backwards just as happily.
        builder.HasIndex(ProjectScoping.PropertyName, nameof(ReconciliationRun.StartedAt));
    }
}
