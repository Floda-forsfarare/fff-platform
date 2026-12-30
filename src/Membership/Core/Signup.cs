using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

/// <summary>A signup as the form sent it: nothing in it is trusted yet.</summary>
public sealed record SignupForm(string? Slug, string? PlanCode, IReadOnlyList<PersonForm?>? People, bool StadgarConsent, bool StadningConsent)
{
    public override string ToString() => nameof(SignupForm);
}

public sealed record PersonForm(
    string? FirstName, string? LastName, string? Personnummer, string? Email, string? Phone, bool Gym, bool Tavlingslicens,
    bool WantsPaddling, IReadOnlyList<string?>? PaddlingGroups, string? GuardianName, string? GuardianContact)
{
    public override string ToString() => nameof(PersonForm);
}

/// <summary>A person who has passed every check.</summary>
public sealed record NewMember(
    string FirstName, string LastName, Personnummer Personnummer, Email? Email, PhoneNumber? Phone, bool Gym, bool CompetitionLicence,
    IReadOnlyList<string> PaddlingGroups, string? GuardianName, string? GuardianContact)
{
    public PricedPerson Priced => new(FirstName, LastName, Personnummer.BirthYear, Gym, CompetitionLicence);

    public override string ToString() => nameof(NewMember);
}

/// <summary>A signup that has passed every check. The first person signed up, and always has an email address.</summary>
public sealed record Signup(Plan Plan, IReadOnlyList<NewMember> People)
{
    public const int MaxPeople = 8;
    private const int MaxText = 200;

    public Email PrimaryEmail => People[0].Email!;

    public override string ToString() => nameof(Signup);

    public static Result<Signup> Parse(SignupForm form, PriceList prices, Season season)
    {
        if (prices.Plan(form.PlanCode) is not { } plan)
            return Invalid("Okänd medlemskapstyp.");
        var people = form.People ?? [];
        if (people.Count > MaxPeople)
            return Invalid($"Max {MaxPeople} personer per hushåll.");

        List<string> errors = [];
        if (people.Count < 1)
            errors.Add("Minst en person krävs.");
        if (!plan.IsHousehold && people.Count > 1)
            errors.Add("Medlemskapstypen gäller en person.");
        if (!form.StadgarConsent)
            errors.Add("Du behöver godkänna stadgarna.");
        if (!form.StadningConsent)
            errors.Add("Du behöver godkänna vår- och höststädningen.");

        List<NewMember> members = [];
        for (var i = 0; i < people.Count; i++)
        {
            var (member, wrong) = ParsePerson(people[i], i, plan, season);
            if (member is not null && members.Any(other => other.Personnummer == member.Personnummer))
                wrong = [.. wrong, "samma personnummer finns två gånger."];
            var who = $"{(Text(people[i]?.FirstName) is { Length: > 0 } name ? name : $"Person {i + 1}")} {Text(people[i]?.LastName)}".Trim();
            errors.AddRange(wrong.Select(error => $"{(who.Length > 80 ? who[..80] : who)}: {error}"));
            if (member is not null)
                members.Add(member);
        }
        return errors.Count > 0 ? Invalid([.. errors]) : new Signup(plan, members);
    }

    private static (NewMember? Member, IReadOnlyList<string> Errors) ParsePerson(PersonForm? person, int index, Plan plan, Season season)
    {
        if (person is null)
            return (null, ["ogiltig."]);

        var (firstName, lastName) = (Text(person.FirstName), Text(person.LastName));
        var (emailText, phoneText) = (Text(person.Email), Text(person.Phone));
        var (email, phone) = (Email.Parse(emailText), PhoneNumber.Parse(phoneText));
        // A phone number, kept in the same form as the others, or an address.
        var (guardianName, guardianContact) = (Text(person.GuardianName), PhoneNumber.Format(Text(person.GuardianContact)));
        var personnummer = Personnummer.Parse(person.Personnummer) is { } parsed && season.AgeOf(parsed.BirthYear) >= 0 ? parsed : null;
        var isMinor = personnummer is not null && season.IsMinor(personnummer.BirthYear);
        var isPrimary = index == 0;
        var groups = person.PaddlingGroups ?? [];

        List<string> errors = [.. new[]
        {
            firstName.Length == 0 || lastName.Length == 0 ? "för- och efternamn krävs." : null,
            new[] { firstName, lastName, emailText, phoneText, guardianName, guardianContact }.Any(text => text.Length > MaxText) ? "ett fält är för långt." : null,
            personnummer is null ? "giltigt personnummer krävs (ÅÅÅÅMMDD-NNNN)." : null,
            isMinor && (guardianName.Length == 0 || guardianContact.Length == 0) ? "målsman (namn och kontakt) krävs för den som är under 18." : null,
            personnummer is null ? null : plan.Refusal(personnummer.BirthYear, season),
            isPrimary && emailText.Length == 0 ? "huvudkontakten behöver e-post." : null,
            // The clubhouse key needs an address of one's own from 18.
            !isPrimary && emailText.Length == 0 && personnummer is not null && !isMinor ? "e-post krävs från 18 år. Nyckeln till klubbhuset skickas dit." : null,
            emailText.Length > 0 && email is null ? "e-postadressen ser inte giltig ut." : null,
            isPrimary && phoneText.Length == 0 ? "huvudkontakten behöver mobilnummer." : null,
            phoneText.Length > 0 && phone is null ? "mobilnumret ser inte giltigt ut." : null,
            !groups.All(PaddlingGroup.Exists) ? "okänd paddlingsgrupp." : null,
            person.WantsPaddling && groups.Count == 0 ? "välj minst en paddlingsgrupp." : null,
        }.OfType<string>()];

        return (personnummer is null ? null : new(
            firstName, lastName, personnummer, email, phone, person.Gym, person.Tavlingslicens,
            person.WantsPaddling ? [.. groups.OfType<string>().Distinct()] : [],
            guardianName.Length > 0 ? guardianName : null, guardianContact.Length > 0 ? guardianContact : null), errors);
    }

    private static string Text(string? value) => value?.Trim() ?? "";

    private static Failure Invalid(params IReadOnlyList<string> messages) => new(FailureKind.Invalid, "invalid_signup", messages);
}
