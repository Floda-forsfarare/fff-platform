using System.Security.Cryptography;
using System.Text;
using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

/// <summary>A signup for a season: its people, what it costs, and whether it is paid.</summary>
public sealed class Household
{
    /// <summary>A checkout lives a day and its webhook can be three days late: anything older was never paid.</summary>
    public static readonly TimeSpan KeepUnpaid = TimeSpan.FromDays(4);

    private Household() { }

    public Guid Id { get; private init; }
    /// <summary>Shown to people: derived from the id, so it says nothing about who pays.</summary>
    public string Reference { get; private init; } = "";
    public int Season { get; private init; }
    public string PlanName { get; private init; } = "";
    /// <summary>As priced at signup, and never calculated again.</summary>
    public List<FeeLine> Lines { get; private init; } = [];
    public Money Total { get; private init; }
    public List<Person> People { get; private init; } = [];
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset? PaidAt { get; private set; }
    /// <summary>When the board's spreadsheet got its rows; the hourly job retries until then.</summary>
    public DateTimeOffset? InSheetAt { get; private set; }
    public DateTimeOffset? AlertedAt { get; private set; }

    public IEnumerable<Person> InOrder => People.OrderBy(person => person.Position);
    public Email PrimaryEmail => Email.Parse(InOrder.First().Email)!;
    public bool HasGym => People.Any(person => person.GymPrice is not null);

    public static Household New(Signup signup, PriceList prices, Season season, PersonnummerSealer sealer, DateTimeOffset now)
    {
        var id = Guid.NewGuid();
        var lines = prices.Lines(signup.Plan, [.. signup.People.Select(person => person.Priced)], season);
        return new()
        {
            Id = id,
            Reference = $"FFF-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToString())))[..8]}",
            Season = season.Year,
            PlanName = signup.Plan.Name,
            Lines = [.. lines],
            Total = lines.Total(),
            CreatedAt = now,
            People = [.. signup.People.Select((person, i) => Person.New(person, i, person.Gym
                ? prices.GymPrice(prices.BandOf(signup.Plan, person.Personnummer.BirthYear, season)) : null, sealer))],
        };
    }

    public void Paid(DateTimeOffset now) => PaidAt ??= now;

    /// <summary>Everyone gets the clubhouse key. Someone without an address shares that of whoever signed up.</summary>
    public string KeyAddressOf(Person person) => (person.Email ?? PrimaryEmail.Address).ToLowerInvariant();

    public void WrittenToSheet(DateTimeOffset now) => InSheetAt = now;

    /// <summary>True once, when the spreadsheet has lacked the paid household for a day.</summary>
    public bool ShouldAlert(DateTimeOffset now)
    {
        if (AlertedAt is not null || now - PaidAt <= TimeSpan.FromDays(1))
            return false;
        AlertedAt = now;
        return true;
    }
}

public sealed class Person
{
    private Person() { }

    public Guid Id { get; private init; }
    public int Position { get; private init; }
    public string FirstName { get; private init; } = "";
    public string LastName { get; private init; } = "";
    public int BirthYear { get; private init; }
    /// <summary>Opened only to register the member in IdrottsArenan, then deleted.</summary>
    public string? SealedPersonnummer { get; private init; }
    public string? Email { get; private init; }
    public string? Phone { get; private init; }
    public string? GuardianName { get; private init; }
    public string? GuardianContact { get; private init; }
    public bool CompetitionLicence { get; private init; }
    public List<string> PaddlingGroups { get; private init; } = [];
    /// <summary>Null without gym access. Free for the youngest, which is 0.</summary>
    public Money? GymPrice { get; private init; }

    internal static Person New(NewMember member, int position, Money? gymPrice, PersonnummerSealer sealer)
    {
        var id = Guid.NewGuid();
        return new()
        {
            Id = id,
            Position = position,
            FirstName = member.FirstName,
            LastName = member.LastName,
            BirthYear = member.Personnummer.BirthYear,
            SealedPersonnummer = sealer.Seal(member.Personnummer, id),
            Email = member.Email?.Address,
            Phone = member.Phone?.Number,
            GuardianName = member.GuardianName,
            GuardianContact = member.GuardianContact,
            CompetitionLicence = member.CompetitionLicence,
            PaddlingGroups = [.. member.PaddlingGroups],
            GymPrice = gymPrice,
        };
    }
}

/// <summary>The checkout id is the key: that is what makes a repeated webhook harmless.</summary>
public sealed class Payment
{
    private Payment() { }

    public string CheckoutId { get; private init; } = "";
    public Guid HouseholdId { get; private init; }
    public Money Amount { get; private init; }
    public DateTimeOffset PaidAt { get; private init; }

    public static Payment New(PaidCheckout paid, DateTimeOffset now) =>
        new() { CheckoutId = paid.CheckoutId, HouseholdId = paid.HouseholdId, Amount = paid.Amount, PaidAt = now };
}
