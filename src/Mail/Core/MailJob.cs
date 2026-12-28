using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Mail.Core;

/// <summary>Sends what is left, and deletes settled mail after 30 days.</summary>
public sealed class MailJob(PlatformDbContext db, SendDueMail sendDueMail, TimeProvider time) : IHourlyJob
{
    public string Name => "mail";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await sendDueMail.RunAsync(cancellationToken);
        var limit = time.GetUtcNow().AddDays(-30);
        await db.Set<OutboxMail>()
            .Where(m => (m.Status == MailStatus.Sent || m.Status == MailStatus.Failed) && m.CreatedAt < limit)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
