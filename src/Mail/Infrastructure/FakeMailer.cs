using System.Collections.Concurrent;
using Fff.Platform.Mail.Core;

namespace Fff.Platform.Mail.Infrastructure;

/// <summary>Keeps the mails instead of sending them: for local runs and tests.</summary>
public sealed class FakeMailer : IMailer
{
    public ConcurrentQueue<(string To, RenderedMail Mail, string Key)> Mails { get; } = [];

    /// <summary>What the next attempts come to.</summary>
    public SendOutcome Outcome { get; set; } = new Sent();

    public Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (Outcome is Sent)
            Mails.Enqueue((to, mail, idempotencyKey));
        return Task.FromResult(Outcome);
    }
}
