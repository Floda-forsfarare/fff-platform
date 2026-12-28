using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Mail.Core;

/// <summary>One pass over the mail that is due. Safe beside another pass.</summary>
public sealed class SendDueMail(PlatformDbContext db, IMailer mailer, IEnumerable<IMailTemplate> templates, TimeProvider time, MailTelemetry telemetry)
{
    /// <summary>Just under the 100 a day of Resend's free plan.</summary>
    public const int DailyBudget = 95;
    /// <summary>What of it only urgent mail may use, so that receipts and reports never stop a login.</summary>
    public const int UrgentReserve = 25;
    public const int MaxAttempts = 8;
    private const int Batch = 20;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await DropOutdatedAsync(now, cancellationToken);
        var room = DailyBudget - await UsedTodayAsync(now, cancellationToken);
        if (room <= 0)
        {
            telemetry.BudgetUsed(DailyBudget);
            return;
        }

        var due = await ClaimAsync(now, Math.Min(Batch, room), urgent: true, cancellationToken);
        var ordinary = Math.Min(Batch, room - UrgentReserve) - due.Count;
        if (ordinary > 0)
            due.AddRange(await ClaimAsync(now, ordinary, urgent: false, cancellationToken));
        else if (room <= UrgentReserve)
            telemetry.BudgetUsed(DailyBudget - UrgentReserve);
        for (var i = 0; i < due.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                foreach (var waiting in due.Skip(i))
                    waiting.Wait("The pass was cut short", now);
                await db.SaveChangesAsync(CancellationToken.None);
                cancellationToken.ThrowIfCancellationRequested();
            }
            var mail = due[i];
            switch (await SendAsync(mail, cancellationToken))
            {
                case Sent:
                    mail.MarkSent(time.GetUtcNow());
                    telemetry.Sent(mail.Template);
                    break;
                case TryLater later when mail.Attempts < MaxAttempts:
                    mail.TryAgain(Masking.Mask(later.Reason), now);
                    telemetry.Retried(mail.Id, mail.Template, later.Reason);
                    break;
                case TryLater later:
                    GiveUp(mail, later.Reason);
                    break;
                case Refused refused:
                    GiveUp(mail, refused.Reason);
                    break;
                case Paused paused:
                    foreach (var waiting in due.Skip(i))
                        waiting.Wait(Masking.Mask(paused.Reason), paused.Until);
                    telemetry.Paused(paused);
                    await db.SaveChangesAsync(CancellationToken.None);
                    return;
            }
            // Not the pass's token: what was sent, and what was not, must be written down.
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    /// <summary>Before any mail is claimed, so that one out of date never uses the budget.</summary>
    private async Task DropOutdatedAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var template in templates)
        {
            if (template.Lifetime is not { } lifetime)
                continue;
            await db.Database.ExecuteSqlAsync($"""
                update outbox_mail as mail set status = 'Failed', last_error = 'Out of date'
                where template = {template.Name} and (status = 'Pending' or (status = 'Sending' and next_attempt_at <= {now}))
                  and (created_at <= {now - lifetime}
                    or exists (select from outbox_mail as newer where newer.template = mail.template and newer."to" = mail."to" and newer.created_at > mail.created_at))
                """, cancellationToken);
        }
    }

    private string[] UrgentTemplates => [.. templates.Where(template => template.IsUrgent).Select(template => template.Name)];

    private void GiveUp(OutboxMail mail, string reason)
    {
        mail.GiveUp(Masking.Mask(reason));
        telemetry.GaveUp(mail.Id, mail.Template, reason);
    }

    private async Task<SendOutcome> SendAsync(OutboxMail mail, CancellationToken cancellationToken)
    {
        RenderedMail rendered;
        try
        {
            rendered = templates.Single(template => template.Name == mail.Template).Render(mail.Payload);
        }
        catch (Exception exception)
        {
            return new Refused($"It could not be rendered: {exception.Message}");
        }
        try
        {
            return await mailer.SendAsync(mail.To, rendered, $"outbox_mail/{mail.Id}", cancellationToken);
        }
        catch (Exception exception)
        {
            return new TryLater(exception.Message);
        }
    }

    /// <summary>
    /// The provider's day is a UTC day. A mail being sent counts too, but not one whose pass died:
    /// it is due again, and would otherwise hold its place in the budget for ever.
    /// </summary>
    private Task<int> UsedTodayAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var midnight = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        return db.Set<OutboxMail>().CountAsync(m => (m.Status == MailStatus.Sending && m.NextAttemptAt > now) || (m.Status == MailStatus.Sent && m.SentAt >= midnight), cancellationToken);
    }

    /// <summary>
    /// Takes due mails for this pass alone. A lease and not a lock, so nothing is held while the
    /// provider is called, and a pass that died leaves its mails to a later one.
    /// </summary>
    private async Task<List<OutboxMail>> ClaimAsync(DateTimeOffset now, int limit, bool urgent, CancellationToken cancellationToken) =>
        [.. (await db.Set<OutboxMail>().FromSql($"""
            update outbox_mail set status = 'Sending', attempts = attempts + 1, next_attempt_at = {now + Lease}
            where id in (
              select id from outbox_mail
              where status in ('Pending', 'Sending') and next_attempt_at <= {now} and (template = any({UrgentTemplates})) = {urgent}
              order by next_attempt_at, created_at
              limit {limit}
              for update skip locked)
            returning *
            """).ToListAsync(cancellationToken)).OrderBy(mail => mail.CreatedAt)];
}
