using Fff.Platform.ClubhouseKeys.Core;
using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Membership.Core;

/// <summary>
/// The provider says a signup is paid, which is what makes it count. The payment and everything it
/// leads to are saved together, so nothing after it can fail the webhook or be done twice.
/// </summary>
public sealed class RecordPayment(PlatformDbContext db, IMailbox mailbox, IClubhouseKeys keys, ISignupSheet sheet, TimeProvider time, MembershipTelemetry telemetry)
{
    public async Task RunAsync(PaidCheckout paid, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Locked, so a second delivery waits and then finds the payment, and the clean-up of unpaid
        // signups waits and then finds this one paid.
        var household = await db.Set<Household>()
            .FromSql($"select * from household where id = {paid.HouseholdId} for update")
            .Include(h => h.People).AsSplitQuery().SingleOrDefaultAsync(cancellationToken);
        if (household is null)
        {
            telemetry.PaymentWithoutSignup(paid.CheckoutId, paid.HouseholdId, paid.Amount);
            return;
        }
        if (await db.Set<Payment>().AnyAsync(p => p.CheckoutId == paid.CheckoutId, cancellationToken))
            return;

        db.Add(Payment.New(paid, now));
        if (paid.Amount != household.Total)
            telemetry.AmountDiffers(household.Reference, household.Total, paid.Amount);
        if (household.PaidAt is not null)
        {
            telemetry.PaidTwice(household.Reference, paid.CheckoutId);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        household.Paid(now);
        mailbox.Queue(household.PrimaryEmail, ReceiptMail.TemplateName, ReceiptMail.PayloadOf(household), MembershipJson.Default.ReceiptPayload);
        await db.SaveChangesAsync(cancellationToken);
        // Everyone gets one, gym or not.
        await keys.OrderAsync(household.People.Select(household.KeyAddressOf), household.Season, household.Reference, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        telemetry.Paid(household.Reference, household.Total);

        // Kept from here on: what fails now is done by the hourly job.
        // At the same time, since the payment provider waits for the answer.
        await Task.WhenAll(WriteToSheetAsync(household), mailbox.SendDueAsync(), keys.CreateDueAsync());
    }

    private async Task WriteToSheetAsync(Household household)
    {
        try
        {
            await sheet.AppendAsync(household, CancellationToken.None);
            household.WrittenToSheet(time.GetUtcNow());
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            telemetry.SheetDeferred(household.Reference, exception);
        }
    }
}
