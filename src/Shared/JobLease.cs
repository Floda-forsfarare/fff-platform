using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fff.Platform.Shared;

/// <summary>Held by the run that is doing a job, so that two at once never do the same work.</summary>
public sealed class JobLease
{
    /// <summary>Longer than any job takes. One that died is taken over by the next hourly run.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);

    public string Name { get; private init; } = "";
    public DateTimeOffset Until { get; private init; }

    /// <summary>Null when another run holds it.</summary>
    public static async Task<DateTimeOffset?> TakeAsync(PlatformDbContext db, string name, DateTimeOffset now)
    {
        var until = now + Longest;
        // One statement: of two at once, exactly one changes the row.
        var taken = await db.Database.ExecuteSqlAsync($"""
            insert into job_lease (name, until) values ({name}, {until})
            on conflict (name) do update set until = excluded.until where job_lease.until <= {now}
            """);
        return taken == 1 ? until : null;
    }

    public static Task ReleaseAsync(PlatformDbContext db, string name, DateTimeOffset until) =>
        db.Set<JobLease>().Where(lease => lease.Name == name && lease.Until == until).ExecuteDeleteAsync();
}

public sealed class JobLeaseConfiguration : IEntityTypeConfiguration<JobLease>
{
    public void Configure(EntityTypeBuilder<JobLease> lease) => lease.ToTable("job_lease").HasKey(l => l.Name);
}
