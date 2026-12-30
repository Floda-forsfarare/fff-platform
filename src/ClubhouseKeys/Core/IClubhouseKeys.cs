using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.ClubhouseKeys.Core;

/// <summary>What other slices use to give someone a key to the clubhouse.</summary>
public interface IClubhouseKeys
{
    /// <summary>
    /// Orders a key for each address that has none for the season, in the caller's transaction: the key
    /// and what it is for are saved together, or neither is.
    /// </summary>
    Task OrderAsync(IEnumerable<string> addresses, int season, string reference, CancellationToken cancellationToken);

    /// <summary>
    /// Creates what is ordered without waiting for the hourly job, for fifteen seconds at most. Call it
    /// when the transaction is committed. Never throws: the job creates what is left.
    /// </summary>
    Task CreateDueAsync();
}

public sealed class ClubhouseKeyOrders(PlatformDbContext db, IServiceScopeFactory scopes, TimeProvider time, ClubhouseKeysTelemetry telemetry) : IClubhouseKeys
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);

    public async Task OrderAsync(IEnumerable<string> addresses, int season, string reference, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // A finished one is due again: it may have been removed in Parakey, which is asked before a key is made.
        // In a fixed order, so that two signups with the same addresses do not wait for each other.
        foreach (var address in addresses.Select(address => address.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal))
            await db.Database.ExecuteSqlAsync($"""
                insert into clubhouse_key (id, address, season, reference, ordered_at, attempts, next_attempt_at)
                values ({Guid.NewGuid()}, {address}, {season}, {reference}, {now}, 0, {now})
                on conflict (address, season) do update set parakey_id = null, attempts = 0, alerted_at = null, next_attempt_at = excluded.next_attempt_at
                where clubhouse_key.parakey_id is not null
                """, cancellationToken);
    }

    public async Task CreateDueAsync()
    {
        using var deadline = new CancellationTokenSource(Deadline);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CreateDueKeys>().RunAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            telemetry.CutShort();
        }
        catch (Exception exception)
        {
            telemetry.PassFailed(exception);
        }
    }
}
