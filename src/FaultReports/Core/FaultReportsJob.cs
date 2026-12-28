using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.FaultReports.Core;

/// <summary>Writes the reports the spreadsheet did not take, and forgets reporters after their time.</summary>
public sealed class FaultReportsJob(PlatformDbContext db, IFaultReportSheet sheet, TimeProvider time, FaultReportsTelemetry telemetry) : IHourlyJob
{
    private const int Batch = 20;

    public string Name => "fault_reports";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var expired = now - FaultReport.KeepReporter;
        await db.Set<FaultReport>()
            .Where(r => r.CreatedAt < expired && (r.Name != null || r.Email != null))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Name, (string?)null).SetProperty(r => r.Email, (string?)null), cancellationToken);

        // One sent in the last minute may still be in its own append.
        var settled = now.AddMinutes(-1);
        var missing = await db.Set<FaultReport>()
            .Where(r => r.InSheetAt == null && r.CreatedAt <= settled)
            .OrderBy(r => r.CreatedAt).Take(Batch).ToListAsync(cancellationToken);
        foreach (var report in missing)
        {
            try
            {
                await sheet.AppendAsync(report, cancellationToken);
                report.WrittenToSheet(time.GetUtcNow());
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                if (report.ShouldAlert(now))
                    telemetry.StillNotInSheet(report.Reference, exception);
                else
                    telemetry.SheetDeferred(report.Reference, exception);
            }
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
