using Fff.Platform.FaultReports.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fff.Platform.FaultReports.Infrastructure;

public sealed class FaultReportConfiguration : IEntityTypeConfiguration<FaultReport>
{
    public void Configure(EntityTypeBuilder<FaultReport> report)
    {
        report.ToTable("fault_report");
        report.Property(r => r.Id).ValueGeneratedNever();
        report.HasIndex(r => r.Reference).IsUnique();
        report.HasIndex(r => r.CreatedAt).HasDatabaseName("fault_report_not_in_sheet").HasFilter("in_sheet_at is null");
    }
}
