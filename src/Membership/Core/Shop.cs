using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Membership.Core;

/// <summary>What is on sale, and what a signup would cost. Nothing a visitor sends is ever a price.</summary>
public sealed class Shop(PriceList prices, IOptions<MembershipOptions> options, TimeProvider time)
{
    public PriceList Prices => prices;
    public Season Season => Season.OnSale(time.GetUtcNow());
    public bool IsOpen => options.Value.SignupOpen;

    /// <summary>Null while signup is open.</summary>
    public Failure? Closed => IsOpen ? null : new(FailureKind.Conflict, "signup_closed", $"Anmälan till säsong {Season} är stängd.");

    public Result<IReadOnlyList<FeeLine>> Quote(string? planCode, IReadOnlyList<PricedPerson?> people)
    {
        if (Closed is { } closed)
            return closed;
        if (prices.Plan(planCode) is not { } plan || people.Count > Signup.MaxPeople || people.Contains(null))
            return new Failure(FailureKind.Invalid, "invalid_quote", "Ogiltig förfrågan.");
        return new(prices.Lines(plan, [.. people.OfType<PricedPerson>()], Season));
    }
}
