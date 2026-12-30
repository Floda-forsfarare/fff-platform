using System.Collections.Concurrent;
using Fff.Platform.Membership.Core;

namespace Fff.Platform.Membership.Infrastructure;

/// <summary>The payment provider and the spreadsheet in memory, for local runs and tests.</summary>
public sealed class FakeMembershipServices : IPayments, ISignupSheet
{
    /// <summary>What a webhook must be signed with here. Its body is "checkout id,household id,kronor".</summary>
    public const string Signature = "fake";

    public ConcurrentQueue<Household> Checkouts { get; } = [];
    public ConcurrentQueue<IReadOnlyList<object>> Rows { get; } = [];
    public bool PaymentsAreDown { get; set; }
    public bool SheetIsDown { get; set; }

    public Task<string> CreateCheckoutAsync(Household household, CancellationToken cancellationToken)
    {
        if (PaymentsAreDown)
            throw new HttpRequestException("The payment provider does not answer");
        Checkouts.Enqueue(household);
        return Task.FromResult($"https://checkout.stripe.com/fake/{household.Id}");
    }

    public PaymentEvent Read(string body, string signature)
    {
        if (signature != Signature)
            return new NotGenuine("The signature is wrong");
        return body.Split(',') is [var checkout, var household, var kr] ? new PaidCheckout(checkout, Guid.Parse(household), new(int.Parse(kr))) : new OtherEvent();
    }

    public Task AppendAsync(Household household, CancellationToken cancellationToken)
    {
        if (SheetIsDown)
            throw new HttpRequestException("The spreadsheet does not answer");
        foreach (var row in GoogleSignupSheet.RowsOf(household))
            Rows.Enqueue(row);
        return Task.CompletedTask;
    }
}
