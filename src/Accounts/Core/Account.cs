using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Core;

/// <summary>
/// Someone who can sign in: an email address they have shown is theirs. Whether it gives them
/// anything is asked of the member register every time, never kept here.
/// </summary>
public sealed class Account : IdentityUser<Guid>
{
    /// <summary>One not used for this long is deleted.</summary>
    public static readonly TimeSpan KeepUnused = TimeSpan.FromDays(365);

    public DateTimeOffset LastSignInAt { get; set; }

    public static Account New(string address) => new() { Id = Guid.NewGuid(), UserName = address, Email = address, EmailConfirmed = true };

    // The base type prints the address.
    public override string ToString() => $"{nameof(Account)} {Id}";
}
