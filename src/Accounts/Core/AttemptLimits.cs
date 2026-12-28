using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Accounts.Core;

/// <summary>Tries at one thing for one account, until <see cref="WindowEndsAt"/>.</summary>
public sealed class AttemptCount
{
    private AttemptCount() { }

    public string Key { get; private init; } = "";
    public int Attempts { get; private init; }
    public DateTimeOffset WindowEndsAt { get; private init; }
}

/// <summary>
/// Counts in the database, in one statement, before anything is compared: many at once get no more tries.
/// Identity's own lockout is counted after, and is not used.
/// </summary>
public sealed class AttemptLimits(PlatformDbContext db, TimeProvider time)
{
    public Task<bool> TakePasswordAsync(Account account, CancellationToken cancellationToken) =>
        TakeAsync($"password:{account.Id}", 10, TimeSpan.FromMinutes(15), cancellationToken);

    /// <summary>Fewer than for a password, since six digits are easier to guess.</summary>
    public Task<bool> TakeSecondFactorAsync(Account account, CancellationToken cancellationToken) =>
        TakeAsync($"second-factor:{account.Id}", 5, TimeSpan.FromHours(1), cancellationToken);

    /// <summary>After a right password. The second factor's count is left: it guards against someone who has the first.</summary>
    public Task ClearPasswordAsync(Account account, CancellationToken cancellationToken) => ClearAsync($"password:{account.Id}", cancellationToken);

    public Task ClearSecondFactorAsync(Account account, CancellationToken cancellationToken) => ClearAsync($"second-factor:{account.Id}", cancellationToken);

    private Task ClearAsync(string key, CancellationToken cancellationToken) => db.Set<AttemptCount>().Where(count => count.Key == key).ExecuteDeleteAsync(cancellationToken);

    private async Task<bool> TakeAsync(string key, int max, TimeSpan window, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await db.Database.ExecuteSqlAsync($"""
            insert into attempt_count (key, attempts, window_ends_at) values ({key}, 1, {now + window})
            on conflict (key) do update set
              attempts = case when attempt_count.window_ends_at <= {now} then 1 else attempt_count.attempts + 1 end,
              window_ends_at = case when attempt_count.window_ends_at <= {now} then excluded.window_ends_at else attempt_count.window_ends_at end
            where attempt_count.window_ends_at <= {now} or attempt_count.attempts < {max}
            """, cancellationToken) == 1;
    }
}
