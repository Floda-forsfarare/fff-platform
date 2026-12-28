using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Accounts.Core;

/// <summary>
/// Mails a code to an address that may sign in. The answer is the same for any address, and takes as
/// long, so it does not tell who is a member.
/// </summary>
public sealed class RequestLoginCode(PlatformDbContext db, AccessRules access, LoginCodes codes, IMailbox mailbox, IOptions<AccountOptions> options, AccountsTelemetry telemetry)
{
    public async Task<Failure?> RunAsync(string? address, CancellationToken cancellationToken)
    {
        if (Email.Parse(address?.ToLowerInvariant()) is not { } email)
            return new(FailureKind.Invalid, "invalid_email", "E-postadressen ser inte giltig ut.");
        await Task.WhenAll(SendAsync(email, cancellationToken), Task.Delay(options.Value.LoginAnswerTime, cancellationToken));
        return null;
    }

    private async Task SendAsync(Email email, CancellationToken cancellationToken)
    {
        if (await access.OfAsync(email.Address, cancellationToken) is null)
        {
            telemetry.Login("unknown_address");
            return;
        }
        // Together, so that a code is never saved without its mail.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await codes.NewAsync(email.Address, cancellationToken) is not { } code)
        {
            telemetry.Login("too_many_codes");
            return;
        }
        mailbox.Queue(email, LoginCodeMail.TemplateName, new(code), AccountsJson.Default.LoginCodePayload);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        telemetry.Login("code_queued");
        await mailbox.SendDueAsync();
    }
}
