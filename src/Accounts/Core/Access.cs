using Fff.Platform.Membership.Core;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Accounts.Core;

public enum Role
{
    Member,
    Board,
}

/// <summary>What an address gives right now: a role, and the members it acts for.</summary>
public sealed record Access(string Address, Role Role, IReadOnlyList<MemberPerson> People)
{
    /// <summary>The board sees everyone's details, so it signs in more often.</summary>
    public TimeSpan SessionLength => Role is Role.Board ? TimeSpan.FromHours(12) : LongestSession;

    public static readonly TimeSpan LongestSession = TimeSpan.FromDays(90);

    public override string ToString() => $"{nameof(Access)} {Role}";
}

public sealed class AccessRules(IMembers members, IOptions<AccountOptions> options)
{
    /// <summary>Null when the address is neither a member's nor the board's.</summary>
    public async Task<Access?> OfAsync(string address, CancellationToken cancellationToken)
    {
        var people = await members.OfAddressAsync(address, cancellationToken);
        if (options.Value.BoardAddresses.Contains(address.ToLowerInvariant()))
            return new(address, Role.Board, people);
        return people.Count > 0 ? new(address, Role.Member, people) : null;
    }
}
