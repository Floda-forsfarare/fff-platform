using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.Shared;

/// <summary>Every run is reported, so that silence can alert.</summary>
public sealed partial class HourlyJobsTelemetry(ILogger<HourlyJobsTelemetry> logger, IMeterFactory meters)
{
    private readonly JobRuns _runs = JobMetrics.CreateJobRuns(meters.Create("fff.jobs"));

    public void Ran(string job)
    {
        _runs.Add(1, job, "ok");
        LogRan(job);
    }

    public void Failed(string job, Exception exception)
    {
        _runs.Add(1, job, "failed");
        LogFailed(job, exception);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hourly job {Job} is already running and was left to that run")]
    public partial void AlreadyRunning(string job);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hourly job {Job} ran")]
    private partial void LogRan(string job);

    [LoggerMessage(Level = LogLevel.Error, Message = "Hourly job {Job} failed")]
    private partial void LogFailed(string job, Exception exception);
}

internal static partial class JobMetrics
{
    [Counter("job", "outcome", Name = "fff.jobs.runs")]
    internal static partial JobRuns CreateJobRuns(Meter meter);
}
