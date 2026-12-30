using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace Fff.Platform.Membership.Infrastructure;

/// <summary>
/// Stripe Checkout. The webhook endpoint in Stripe must be made on this library's API version
/// (StripeConfiguration.ApiVersion): an event of another version is refused, which Stripe shows.
/// </summary>
public sealed class StripePayments(HttpClient http, IOptions<StripeOptions> options) : IPayments
{
    private const string HouseholdId = "household_id";

    public async Task<string> CreateCheckoutAsync(Household household, CancellationToken cancellationToken)
    {
        var client = new StripeClient(options.Value.SecretKey, httpClient: new SystemNetHttpClient(http, enableTelemetry: false));
        var session = await new SessionService(client).CreateAsync(new SessionCreateOptions
        {
            Mode = "payment",
            // Said here, or Checkout offers whatever the account has switched on.
            AllowedPaymentMethodTypes = ["card"],
            SuccessUrl = options.Value.SuccessUrl,
            CancelUrl = options.Value.CancelUrl,
            CustomerEmail = household.PrimaryEmail.Address,
            // All the webhook has to join a payment to its signup.
            Metadata = new() { [HouseholdId] = household.Id.ToString() },
            LineItems = [.. household.Lines.Where(line => line.Amount != Money.Zero).Select(line => new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new() { Currency = "sek", UnitAmount = line.Amount.Kr * 100L, ProductData = new() { Name = line.Label } },
            })],
        }, new RequestOptions { IdempotencyKey = $"checkout-{household.Id}" }, cancellationToken);
        return session.Url;
    }

    public PaymentEvent Read(string body, string signature)
    {
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(body, signature, options.Value.WebhookSecret);
        }
        catch (StripeException exception)
        {
            return new NotGenuine(exception.Message);
        }

        // A test event at a live deployment, or the reverse, is a mistake in the settings and no payment.
        var isLive = options.Value.SecretKey.StartsWith("sk_live_", StringComparison.Ordinal);
        return stripeEvent is { Type: EventTypes.CheckoutSessionCompleted or EventTypes.CheckoutSessionAsyncPaymentSucceeded, Data.Object: Session session }
            && stripeEvent.Livemode == isLive
            // "Completed" also comes for a method that has not paid yet.
            && session is { PaymentStatus: "paid", Currency: "sek", AmountTotal: { } amount }
            && session.Metadata?.TryGetValue(HouseholdId, out var id) == true && Guid.TryParse(id, out var householdId)
                ? new PaidCheckout(session.Id, householdId, new((int)(amount / 100)))
                : new OtherEvent();
    }
}
