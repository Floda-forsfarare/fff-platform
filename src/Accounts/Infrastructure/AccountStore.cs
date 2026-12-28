using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Fff.Platform.Accounts.Infrastructure;

/// <summary>
/// Identity's store, which keeps the app's key and the recovery codes in the clear. Here they are
/// encrypted: a copy of the database must not be enough to pass the second factor.
/// </summary>
public sealed class AccountStore(PlatformDbContext db, IDataProtectionProvider provider) : UserOnlyStore<Account, PlatformDbContext, Guid>(db)
{
    private readonly IDataProtector _protector = provider.CreateProtector("account-token");

    public override Task SetTokenAsync(Account user, string loginProvider, string name, string? value, CancellationToken cancellationToken) =>
        base.SetTokenAsync(user, loginProvider, name, value is null ? null : _protector.Protect(value), cancellationToken);

    public override async Task<string?> GetTokenAsync(Account user, string loginProvider, string name, CancellationToken cancellationToken) =>
        await base.GetTokenAsync(user, loginProvider, name, cancellationToken) is { } value ? _protector.Unprotect(value) : null;
}
