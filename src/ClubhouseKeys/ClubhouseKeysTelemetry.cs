using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.ClubhouseKeys;

public sealed partial class ClubhouseKeysTelemetry(ILogger<ClubhouseKeysTelemetry> logger, IMeterFactory meters)
{
    private readonly KeyAttempts _attempts = ClubhouseKeysMetrics.CreateKeyAttempts(meters.Create("fff.clubhouse_keys"));

    public void Exists(string reference, bool isNew)
    {
        _attempts.Add(1, isNew ? "created" : "found");
        LogExists(reference, isNew);
    }

    public void Failed(string reference, int attempts, Exception exception, bool needsPerson)
    {
        _attempts.Add(1, "failed");
        if (needsPerson)
            LogNeedsPerson(reference, attempts, exception);
        else
            LogFailed(reference, attempts, exception);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating clubhouse keys took too long; the hourly job creates the rest")]
    public partial void CutShort();

    [LoggerMessage(Level = LogLevel.Error, Message = "Creating clubhouse keys failed; the hourly job tries again")]
    public partial void PassFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} clubhouse keys are held back, since ClubhouseKeys:AllowedEmails does not allow their addresses")]
    public partial void HeldBack(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "A clubhouse key for signup {Reference} exists (new: {IsNew})")]
    private partial void LogExists(string reference, bool isNew);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A clubhouse key for signup {Reference} failed at attempt {Attempts} and is tried again")]
    private partial void LogFailed(string reference, int attempts, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A clubhouse key for signup {Reference} may not have been created after {Attempts} attempts: look in Parakey, but make no key by hand, since the hourly job keeps trying every hour")]
    private partial void LogNeedsPerson(string reference, int attempts, Exception exception);
}

internal static partial class ClubhouseKeysMetrics
{
    [Counter("outcome", Name = "fff.clubhouse_keys.attempts")]
    internal static partial KeyAttempts CreateKeyAttempts(Meter meter);
}
