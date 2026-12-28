using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fff.Platform.ClubhouseKeys.Core;

/// <summary>Creates the keys that are ordered and not there yet. Safe beside another pass.</summary>
public sealed class CreateDueKeys(PlatformDbContext db, IDoorSystem door, IOptions<ClubhouseKeysOptions> options, TimeProvider time, ClubhouseKeysTelemetry telemetry)
{
    /// <summary>Longer than a pass is given, so a key is never worked on by two.</summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // One at a time: a pass that is cut short holds back only the key it was working on.
        while (await ClaimAsync(cancellationToken) is { } key)
        {
            try
            {
                var found = await door.FindAsync(key, cancellationToken);
                key.Exists(found ?? await door.CreateAsync(key, cancellationToken));
                telemetry.Exists(key.Reference, isNew: found is null);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                var now = time.GetUtcNow();
                key.TryAgain(now);
                telemetry.Failed(key.Reference, key.Attempts, exception, needsPerson: key.ShouldAlert(now));
            }
            // Not the pass's token: what Parakey has done must be written down.
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// A lease and not a lock, so nothing is held while Parakey is called. Addresses that are not
    /// allowed stay ordered, and get their key when they are.
    /// </summary>
    private async Task<ClubhouseKey?> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var season = SwedishTime.Date(now).Year;
        var claimed = await db.Set<ClubhouseKey>().FromSql($"""
            update clubhouse_key set attempts = attempts + 1, next_attempt_at = {now + Lease}
            where id = (
              select id from clubhouse_key
              where parakey_id is null and next_attempt_at <= {now} and season >= {season}
                and ({options.Value.AllowsEveryone} or address = any({options.Value.AllowedAddresses}))
              order by next_attempt_at, ordered_at
              limit 1
              for update skip locked)
            returning *
            """).AsNoTracking().ToListAsync(cancellationToken);
        if (claimed is not [var key])
            return null;
        // Tracked afresh: one that comes back for its second attempt has new values in the database.
        db.ChangeTracker.Clear();
        db.Attach(key);
        return key;
    }
}
