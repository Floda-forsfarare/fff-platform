using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

public enum GymBand
{
    Free,
    Junior,
    Adult,
    Pensioner,
}

/// <param name="Gym">What an adult on the plan pays for the gym. Children are priced by age, whatever the plan.</param>
/// <param name="MinAge">By the age turned during the season; null is open.</param>
public sealed record Plan(string Code, string Name, Money Price, bool IsHousehold, GymBand Gym, int? MinAge = null, int? MaxAge = null)
{
    public int? BornFrom(Season season) => season.Year - MaxAge;

    public int? BornUntil(Season season) => season.Year - MinAge;

    /// <summary>Why the plan is not open to someone, in words for them; null when it is.</summary>
    public string? Refusal(int birthYear, Season season)
    {
        if (!(birthYear < BornFrom(season)) && !(birthYear > BornUntil(season)))
            return null;
        return MaxAge is null
            ? $"{Name} gäller den som fyller minst {MinAge} år under {season}, alltså född {BornUntil(season)} eller tidigare."
            : $"{Name} gäller den som fyller högst {MaxAge} år under {season}, alltså född {BornFrom(season)} eller senare.";
    }
}

public sealed record FeeLine(string Label, Money Amount)
{
    // The label holds a name.
    public override string ToString() => $"{nameof(FeeLine)} {Amount}";
}

/// <summary>What decides a person's price. The birth year is null in a form that is not filled in yet.</summary>
public sealed record PricedPerson(string FirstName, string LastName, int? BirthYear, bool Gym, bool CompetitionLicence)
{
    public override string ToString() => nameof(PricedPerson);
}

/// <summary>What the club charges. In code, so that a price that is missing does not compile.</summary>
public sealed record PriceList(IReadOnlyList<Plan> Plans, Money GymForAdults, int GymJuniorDiscount, int GymPensionerDiscount, int GymFreeBelowAge)
{
    private const int JuniorBelowAge = 20;

    /// <summary>The annual meeting's fees, and the board's gym prices of 2026-12-02: pensioners pay as adults.</summary>
    public static PriceList Club { get; } = new(
        [
            new("senior", "Vuxen", new(450), IsHousehold: false, GymBand.Adult),
            new("junior", "Junior", new(300), IsHousehold: false, GymBand.Junior, MaxAge: 19),
            new("pensionar", "Pensionär", new(300), IsHousehold: false, GymBand.Pensioner, MinAge: 65),
            new("familj", "Familj", new(600), IsHousehold: true, GymBand.Adult),
        ],
        GymForAdults: new(800), GymJuniorDiscount: 50, GymPensionerDiscount: 0, GymFreeBelowAge: 12);

    public Plan? Plan(string? code) => Plans.SingleOrDefault(plan => plan.Code == code);

    public Money GymPrice(GymBand band) => band switch
    {
        GymBand.Free => Money.Zero,
        GymBand.Junior => GymForAdults.Less(GymJuniorDiscount),
        GymBand.Pensioner => GymForAdults.Less(GymPensionerDiscount),
        GymBand.Adult => GymForAdults,
        _ => throw new ArgumentOutOfRangeException(nameof(band)),
    };

    public GymBand BandOf(Plan plan, int? birthYear, Season season) => (birthYear is { } year ? season.AgeOf(year) : int.MaxValue) switch
    {
        var age when age < GymFreeBelowAge => GymBand.Free,
        < JuniorBelowAge => GymBand.Junior,
        _ => plan.Gym,
    };

    /// <summary>The one source for the form's summary, the checkout and the receipt.</summary>
    public IReadOnlyList<FeeLine> Lines(Plan plan, IReadOnlyList<PricedPerson> people, Season season) =>
    [
        new($"Medlemskap {plan.Name} (säsong {season})", plan.Price),
        .. from person in people
           where person.Gym
           let band = BandOf(plan, person.BirthYear, season)
           select new FeeLine($"{Named("Gymaccess", person)} ({NameOf(band)})", GymPrice(band)),
        .. from person in people where person.CompetitionLicence select new FeeLine(Named("Tävlingslicens", person), Money.Zero),
    ];

    private static string Named(string what, PricedPerson person) =>
        string.Join(' ', $"{what} {person.FirstName} {person.LastName}".Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string NameOf(GymBand band) => band switch
    {
        GymBand.Free => "barn",
        GymBand.Junior => "junior",
        GymBand.Adult => "vuxen",
        GymBand.Pensioner => "pensionär",
        _ => throw new ArgumentOutOfRangeException(nameof(band)),
    };
}

public static class FeeLines
{
    public static Money Total(this IEnumerable<FeeLine> lines) => lines.Aggregate(Money.Zero, (sum, line) => sum + line.Amount);
}
