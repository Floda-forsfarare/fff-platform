using System.Diagnostics.Metrics;
using Fff.Platform.Shared;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.Membership;

/// <summary>Errors here reach a person's phone: each is money or a member that needs someone.</summary>
public sealed partial class MembershipTelemetry(ILogger<MembershipTelemetry> logger, IMeterFactory meters)
{
    private readonly Signups _signups = MembershipMetrics.CreateSignups(meters.Create("fff.membership"));

    public void SignedUp(string reference, int people, Money total)
    {
        _signups.Add(1, "started");
        LogSignedUp(reference, people, total.Kr);
    }

    public void Paid(string reference, Money total)
    {
        _signups.Add(1, "paid");
        LogPaid(reference, total.Kr);
    }

    public void PaymentWithoutSignup(string checkoutId, Guid householdId, Money amount) => LogPaymentWithoutSignup(checkoutId, amount.Kr, householdId);

    public void AmountDiffers(string reference, Money expected, Money paid) => LogAmountDiffers(reference, expected.Kr, paid.Kr);

    [LoggerMessage(Level = LogLevel.Error, Message = "The checkout for signup {Reference} could not be started")]
    public partial void CheckoutFailed(string reference, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Signup {Reference} is paid twice: checkout {CheckoutId} needs a refund")]
    public partial void PaidTwice(string reference, string checkoutId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A payment webhook was refused: {Reason}")]
    public partial void WebhookRefused(string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Signup {Reference} is not in the spreadsheet yet; the hourly job tries again")]
    public partial void SheetDeferred(string reference, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Signup {Reference} is paid, but still not in the spreadsheet after a day")]
    public partial void StillNotInSheet(string reference, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Signup {Reference} started for {People} people, {TotalKr} kr")]
    private partial void LogSignedUp(string reference, int people, int totalKr);

    [LoggerMessage(Level = LogLevel.Information, Message = "Signup {Reference} is paid, {TotalKr} kr")]
    private partial void LogPaid(string reference, int totalKr);

    [LoggerMessage(Level = LogLevel.Error, Message = "Checkout {CheckoutId} paid {AmountKr} kr for a signup that does not exist ({HouseholdId}): it needs a refund or a member")]
    private partial void LogPaymentWithoutSignup(string checkoutId, int amountKr, Guid householdId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Signup {Reference} costs {ExpectedKr} kr, but {PaidKr} kr was paid")]
    private partial void LogAmountDiffers(string reference, int expectedKr, int paidKr);
}

internal static partial class MembershipMetrics
{
    [Counter("stage", Name = "fff.membership.signups")]
    internal static partial Signups CreateSignups(Meter meter);
}
