using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Accounts.Core;

/// <summary>Deletes used up codes, and accounts nobody has used for a year.</summary>
public sealed class AccountsJob(PlatformDbContext db, TimeProvider time) : IHourlyJob
{
    public string Name => "accounts";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await db.Set<LoginCode>().Where(code => code.HourEndsAt < now && code.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
        await db.Set<AttemptCount>().Where(count => count.WindowEndsAt < now).ExecuteDeleteAsync(cancellationToken);
        var unused = now - Account.KeepUnused;
        await db.Set<Account>().Where(account => account.LastSignInAt < unused).ExecuteDeleteAsync(cancellationToken);
    }
}
