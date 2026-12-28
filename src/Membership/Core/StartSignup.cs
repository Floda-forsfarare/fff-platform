using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

public sealed record StartedCheckout(string Url, Money Total);

/// <summary>Keeps a signup, unpaid, and starts its payment.</summary>
public sealed class StartSignup(PlatformDbContext db, Shop shop, PersonnummerSealer sealer, IPayments payments, SignupAttempts attempts, TimeProvider time, MembershipTelemetry telemetry)
{
    public async Task<Result<StartedCheckout>> RunAsync(SignupForm form, CancellationToken cancellationToken) =>
        shop.Closed ?? await (Signup.Parse(form, shop.Prices, shop.Season) switch
        {
            Failure failure => Task.FromResult<Result<StartedCheckout>>(failure),
            Signup signup when !attempts.Allows(signup.PrimaryEmail) => Task.FromResult<Result<StartedCheckout>>(SignupAttempts.Refusal),
            Signup signup => StartAsync(Household.New(signup, shop.Prices, shop.Season, sealer, time.GetUtcNow()), cancellationToken),
        });

    private async Task<Result<StartedCheckout>> StartAsync(Household household, CancellationToken cancellationToken)
    {
        // The checkout first: when the provider fails, nothing is left behind here.
        string url;
        try
        {
            url = await payments.CreateCheckoutAsync(household, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            telemetry.CheckoutFailed(household.Reference, exception);
            return new Failure(FailureKind.Unavailable, "payment_unavailable", "Betalningen kunde inte startas. Försök igen om en stund.");
        }

        db.Add(household);
        await db.SaveChangesAsync(cancellationToken);
        telemetry.SignedUp(household.Reference, household.People.Count, household.Total);
        return new StartedCheckout(url, household.Total);
    }
}
