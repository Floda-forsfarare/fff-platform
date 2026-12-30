using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Accounts.Core;

/// <summary>
/// Mails a code to an address that may sign in. The answer is the same for any address, and takes as
/// long, so it does not tell who is a member: it never waits for the mail provider, unless the answer
/// time is zero and there is nothing to hide it in.
/// </summary>
public sealed class RequestLoginCode(PlatformDbContext db, AccessRules access, LoginCodes codes, IMailbox mailbox, UnfinishedMail unfinished, IOptions<AccountOptions> options, TimeProvider time, AccountsTelemetry telemetry)
{
    public async Task<Failure?> RunAsync(string? address, CancellationToken cancellationToken)
    {
        if (Email.Parse(address?.ToLowerInvariant()) is not { } email)
            return new(FailureKind.Invalid, "invalid_email", "E-postadressen ser inte giltig ut.");
        var answerTime = options.Value.LoginAnswerTime;
        await Task.WhenAll(SendAsync(email, answerTime == TimeSpan.Zero, cancellationToken), Task.Delay(answerTime, cancellationToken));
        return null;
    }

    private async Task SendAsync(Email email, bool waitForMail, CancellationToken cancellationToken)
    {
        if (await access.OfAsync(email.Address, cancellationToken) is null)
        {
            telemetry.Login("unknown_address");
            return;
        }
        // Together, so that a code is never saved without its mail.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // The new code locks the address's row, so requests at once are counted one by one. Refused, it is rolled back.
        if (await codes.NewAsync(email.Address, cancellationToken) is not { } code || await HasHadTheDaysMailsAsync(email.Address, cancellationToken))
        {
            telemetry.Login("too_many_codes");
            return;
        }
        mailbox.Queue(email, LoginCodeMail.TemplateName, new(code), AccountsJson.Default.LoginCodePayload);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        telemetry.Login("code_queued");
        // It never throws, and has a scope and a deadline of its own, so it may outlive the request.
        var sending = mailbox.SendDueAsync();
        if (waitForMail)
            await sending;
        else
            unfinished.Add(sending);
    }

    private async Task<bool> HasHadTheDaysMailsAsync(string address, CancellationToken cancellationToken)
    {
        var dayAgo = time.GetUtcNow().AddDays(-1);
        return await db.Set<OutboxMail>().CountAsync(mail => mail.Template == LoginCodeMail.TemplateName && mail.To == address && mail.CreatedAt > dayAgo, cancellationToken) >= LoginCode.MaxPerDay;
    }
}
