using System.Diagnostics.Metrics;
using Fff.Platform.Mail.Core;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.Mail;

public sealed partial class MailTelemetry(ILogger<MailTelemetry> logger, IMeterFactory meters)
{
    private readonly MailAttempts _attempts = MailMetrics.CreateMailAttempts(meters.Create("fff.mail"));

    public void Sent(string template) => _attempts.Add(1, template, "sent");

    public void Retried(Guid id, string template, string reason)
    {
        _attempts.Add(1, template, "retried");
        LogRetried(id, template, reason);
    }

    /// <summary>An error, which reaches a person's phone.</summary>
    public void GaveUp(Guid id, string template, string reason)
    {
        _attempts.Add(1, template, "gave_up");
        LogGaveUp(id, template, reason);
    }

    public void Paused(Paused paused) => LogPaused(paused.NeedsPerson ? LogLevel.Error : LogLevel.Warning, paused.Until, paused.Reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The day's budget of {Budget} mails is used")]
    public partial void BudgetUsed(int budget);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending due mail took too long for a visitor to wait; the hourly job sends the rest")]
    public partial void CutShort();

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending due mail failed; the hourly job tries again")]
    public partial void SendingFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mail {Id} ({Template}) was not sent and is tried again: {Reason}")]
    private partial void LogRetried(Guid id, string template, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Mail {Id} ({Template}) could not be sent: {Reason}")]
    private partial void LogGaveUp(Guid id, string template, string reason);

    [LoggerMessage(Message = "Sending mail is paused until {Until}: {Reason}")]
    private partial void LogPaused(LogLevel level, DateTimeOffset until, string reason);
}

internal static partial class MailMetrics
{
    [Counter("template", "outcome", Name = "fff.mail.attempts")]
    internal static partial MailAttempts CreateMailAttempts(Meter meter);
}
