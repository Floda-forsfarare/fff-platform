namespace Fff.Platform.Mail.Core;

public sealed record Sent;

/// <summary>Another attempt may work.</summary>
public sealed record TryLater(string Reason);

/// <summary>This mail will never be taken.</summary>
public sealed record Refused(string Reason);

/// <summary>No mail can go until then.</summary>
/// <param name="NeedsPerson">A key or a domain to fix, not a quota that passes.</param>
public sealed record Paused(DateTimeOffset Until, string Reason, bool NeedsPerson);

public union SendOutcome(Sent, TryLater, Refused, Paused);

public interface IMailer
{
    Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken);
}
