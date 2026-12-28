using Fff.Platform.Shared;

namespace Fff.Platform.FaultReports.Core;

/// <summary>The open reports the site shows, newest first, so that a known fault is not reported again.</summary>
public sealed class ListFaultReports(IFaultReportSheet sheet, FaultReportsTelemetry telemetry)
{
    public async Task<Result<IReadOnlyList<SheetReport>>> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<SheetReport> shown = [.. (await sheet.RowsAsync(cancellationToken)).Where(row => row.IsShown).Reverse()];
            return new(shown);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            telemetry.ListFailed(exception);
            return new Failure(FailureKind.Unavailable, "list_unavailable", "Listan kunde inte hämtas just nu.");
        }
    }
}
