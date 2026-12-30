using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Accounts.Core;

/// <summary>Ends all the sessions of an account, or a copy of the cookie would go on working.</summary>
public sealed class EndSessions(PlatformDbContext db)
{
    /// <summary>One statement, so it cannot lose to a sign-in or another logout at the same time.</summary>
    public Task OfAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var (security, concurrency) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        return db.Set<Account>().Where(account => account.Id == accountId).ExecuteUpdateAsync(set => set
            .SetProperty(account => account.SecurityStamp, security)
            // Or a save that has read the old stamp would write it back.
            .SetProperty(account => account.ConcurrencyStamp, concurrency), cancellationToken);
    }
}
