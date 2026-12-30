using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Membership.Core;

public sealed record MemberPerson(Guid Id, string FirstName, string LastName)
{
    public override string ToString() => nameof(MemberPerson);
}

/// <summary>Who the members are, for other slices.</summary>
public interface IMembers
{
    /// <summary>
    /// The members an email address stands for: whoever gave it, and with the address of the one who
    /// signed up also those in the household who have none. Empty when it is no member's.
    /// </summary>
    Task<IReadOnlyList<MemberPerson>> OfAddressAsync(string address, CancellationToken cancellationToken);
}

public sealed class Members(PlatformDbContext db, TimeProvider time) : IMembers
{
    public async Task<IReadOnlyList<MemberPerson>> OfAddressAsync(string address, CancellationToken cancellationToken)
    {
        var lower = address.ToLowerInvariant();
        // Who joins in December for the next year is a member at once.
        var year = SwedishTime.Date(time.GetUtcNow()).Year;
        var people = await db.Set<Household>()
            .Where(h => h.PaidAt != null && h.Season >= year)
            .SelectMany(h => h.People, (h, p) => new { Household = h, Person = p })
            .Where(x => x.Person.Email != null
                ? x.Person.Email.ToLower() == lower
                : x.Household.People.Any(first => first.Position == 0 && first.Email!.ToLower() == lower))
            .OrderByDescending(x => x.Household.Season).ThenBy(x => x.Person.Position)
            .Select(x => new { x.Person.Id, x.Person.FirstName, x.Person.LastName, x.Person.BirthYear })
            .Take(50).ToListAsync(cancellationToken);
        // Who has paid for this year and the next is in both signups: the newest counts.
        return [.. people.DistinctBy(p => (p.FirstName.ToUpperInvariant(), p.LastName.ToUpperInvariant(), p.BirthYear)).Select(p => new MemberPerson(p.Id, p.FirstName, p.LastName))];
    }
}
