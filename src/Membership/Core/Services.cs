using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

public sealed record PaidCheckout(string CheckoutId, Guid HouseholdId, Money Amount);

/// <summary>Genuine, but not about a payment of ours.</summary>
public sealed record OtherEvent;

public sealed record NotGenuine(string Reason);

public union PaymentEvent(PaidCheckout, OtherEvent, NotGenuine);

public interface IPayments
{
    /// <summary>Returns the address of the checkout page. Asking again for the same household gives the same checkout.</summary>
    Task<string> CreateCheckoutAsync(Household household, CancellationToken cancellationToken);

    /// <summary>What the provider's webhook says, once its signature is checked against the raw body.</summary>
    PaymentEvent Read(string body, string signature);
}

/// <summary>The board's spreadsheet of paid signups. Never a personnummer.</summary>
public interface ISignupSheet
{
    Task AppendAsync(Household household, CancellationToken cancellationToken);
}
