using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Membership.Core;

/// <summary>Deletes signups that were never paid or are out of time, and writes the rows the spreadsheet did not take.</summary>
public sealed class MembershipJob(PlatformDbContext db, ISignupSheet sheet, TimeProvider time, MembershipTelemetry telemetry) : IHourlyJob
{
    private const int Batch = 20;

    public string Name => "membership";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var abandoned = now - Household.KeepUnpaid;
        // The privacy policy: gone once someone has not been a member for a whole calendar year.
        var lastKeptSeason = SwedishTime.Date(now).Year - 1;
        await db.Set<Household>()
            .Where(h => (h.PaidAt == null && h.CreatedAt < abandoned) || h.Season < lastKeptSeason)
            .ExecuteDeleteAsync(cancellationToken);

        // One paid in the last minute may still be in its own append.
        var settled = now.AddMinutes(-1);
        var missing = await db.Set<Household>().Include(h => h.People)
            .Where(h => h.PaidAt <= settled && h.InSheetAt == null)
            .OrderBy(h => h.PaidAt).Take(Batch).ToListAsync(cancellationToken);
        foreach (var household in missing)
        {
            try
            {
                await sheet.AppendAsync(household, cancellationToken);
                household.WrittenToSheet(time.GetUtcNow());
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                if (household.ShouldAlert(now))
                    telemetry.StillNotInSheet(household.Reference, exception);
                else
                    telemetry.SheetDeferred(household.Reference, exception);
            }
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
