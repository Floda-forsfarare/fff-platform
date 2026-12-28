using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fff.Platform.ClubhouseKeys.Core;

/// <summary>Creates the keys that did not come with the payment, and forgets old ones.</summary>
public sealed class ClubhouseKeysJob(PlatformDbContext db, CreateDueKeys createDueKeys, IOptions<ClubhouseKeysOptions> options, TimeProvider time, ClubhouseKeysTelemetry telemetry) : IHourlyJob
{
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(3);

    public string Name => "clubhouse-keys";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var year = SwedishTime.Date(time.GetUtcNow()).Year;
        // As long as the signup: a whole calendar year after the season. The access ends with the season.
        await db.Set<ClubhouseKey>().Where(key => key.Season < year - 1).ExecuteDeleteAsync(cancellationToken);

        if (!options.Value.AllowsEveryone)
        {
            var allowed = options.Value.AllowedAddresses;
            var held = await db.Set<ClubhouseKey>().CountAsync(key => key.ParakeyId == null && key.Season >= year && !allowed.Contains(key.Address), cancellationToken);
            if (held > 0)
                telemetry.HeldBack(held);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Deadline);
        try
        {
            await createDueKeys.RunAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            telemetry.CutShort();
        }
    }
}
