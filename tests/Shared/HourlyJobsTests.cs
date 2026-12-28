using System.Net;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Fff.Platform.Tests.Shared;

public sealed class HourlyJobsTests(PlatformFixture platform)
{
    [Fact]
    public async Task Only_the_scheduler_may_run_the_jobs()
    {
        await using var app = await platform.AppAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.RunHourlyJobsAsync("wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.RunHourlyJobsAsync()).StatusCode);
    }

    [Fact]
    public async Task A_job_that_fails_does_not_stop_the_others_and_is_seen()
    {
        var ran = new CountingJob();
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services =>
            services.AddSingleton<IHourlyJob, FailingJob>().AddSingleton<IHourlyJob>(ran)));
        Assert.Equal(HttpStatusCode.InternalServerError, (await app.RunHourlyJobsAsync()).StatusCode);
        Assert.Equal(1, ran.Runs);
    }

    [Fact]
    public async Task Two_runs_at_once_do_the_work_once_and_the_next_run_does_it_again()
    {
        var job = new CountingJob { Takes = TimeSpan.FromMilliseconds(500) };
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services => services.AddSingleton<IHourlyJob>(job)));
        await Task.WhenAll(app.RunHourlyJobsAsync(), app.RunHourlyJobsAsync());
        Assert.Equal(1, job.Runs);
        await app.RunHourlyJobsAsync();
        Assert.Equal(2, job.Runs);
    }

    [Fact]
    public async Task A_scheduler_that_hangs_up_does_not_stop_the_jobs()
    {
        var slow = new CountingJob { Takes = TimeSpan.FromMilliseconds(500) };
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services => services.AddSingleton<IHourlyJob>(slow)));
        using var hangsUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.RunHourlyJobsAsync(cancellationToken: hangsUp.Token));
        Assert.True(SpinWait.SpinUntil(() => slow.Finished == 1, TimeSpan.FromSeconds(10)));
    }

    private sealed class FailingJob : IHourlyJob
    {
        public string Name => "failing";
        public Task RunAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("broken");
    }

    private sealed class CountingJob : IHourlyJob
    {
        private int _runs;

        public TimeSpan Takes { get; init; }
        public int Runs => _runs;
        public int Finished { get; private set; }
        public string Name => "counting";

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            await Task.Delay(Takes, cancellationToken);
            Finished++;
        }
    }
}
