namespace Fff.Platform.Mail.Core;

public enum MailStatus
{
    Pending,
    Sending,
    Sent,
    Failed,
}

/// <summary>A mail to send. The id is also the provider's idempotency key, so one sent twice is delivered once.</summary>
public sealed class OutboxMail
{
    private OutboxMail() { }

    public Guid Id { get; private init; }
    public string To { get; private init; } = "";
    public string Template { get; private init; } = "";
    public string Payload { get; private init; } = "";
    public MailStatus Status { get; private set; }
    /// <summary>Counted when the mail is claimed.</summary>
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }

    public static OutboxMail New(string to, string template, string payload, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(now), To = to, Template = template, Payload = payload, CreatedAt = now, NextAttemptAt = now };

    public void MarkSent(DateTimeOffset now) => (Status, SentAt, LastError) = (MailStatus.Sent, now, null);

    public void GiveUp(string reason) => (Status, LastError) = (MailStatus.Failed, reason);

    /// <summary>A minute after the first failure, doubling, at most six hours.</summary>
    public void TryAgain(string reason, DateTimeOffset now) => (Status, LastError, NextAttemptAt) =
        (MailStatus.Pending, reason, now + TimeSpan.FromMinutes(Math.Min(360, Math.Pow(2, Attempts - 1))));

    /// <summary>It was never handed to the provider, which costs the mail no attempt.</summary>
    public void Wait(string reason, DateTimeOffset until) => (Status, LastError, NextAttemptAt, Attempts) =
        (MailStatus.Pending, reason, until, Attempts - 1);
}
