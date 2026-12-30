using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.FaultReports;

public sealed partial class FaultReportsTelemetry(ILogger<FaultReportsTelemetry> logger, IMeterFactory meters)
{
    private readonly FaultReportsReceived _received = FaultReportsMetrics.CreateFaultReportsReceived(meters.Create("fff.fault_reports"));

    public void Received(string reference, int photos)
    {
        _received.Add(1);
        LogReceived(reference, photos);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A fault report failed the robot check")]
    public partial void CaptchaRefused();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fault report {Reference} is not in the spreadsheet yet; the hourly job tries again")]
    public partial void SheetDeferred(string reference, Exception exception);

    /// <summary>An error, which reaches a person's phone: once per report.</summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Fault report {Reference} is still not in the spreadsheet after a day")]
    public partial void StillNotInSheet(string reference, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The list of fault reports could not be read")]
    public partial void ListFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Fault report {Reference} received with {Photos} photos")]
    private partial void LogReceived(string reference, int photos);
}

internal static partial class FaultReportsMetrics
{
    [Counter(Name = "fff.fault_reports.received")]
    internal static partial FaultReportsReceived CreateFaultReportsReceived(Meter meter);
}
