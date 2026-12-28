using System.Net;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Fff.Platform.Tests.Shared;

public sealed class HourlyJobsTests(PlatformFixture platform)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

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
        var job = new CountingJob(waits: true);
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services => services.AddSingleton<IHourlyJob>(job)));
        var first = app.RunHourlyJobsAsync();
        await job.Started.WaitAsync(Cancel);
        await app.RunHourlyJobsAsync();
        job.LetFinish();
        await first;
        Assert.Equal(1, job.Runs);
        await app.RunHourlyJobsAsync();
        Assert.Equal(2, job.Runs);
    }

    [Fact]
    public async Task A_scheduler_that_hangs_up_does_not_stop_the_jobs()
    {
        var slow = new CountingJob(waits: true);
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services => services.AddSingleton<IHourlyJob>(slow)));
        using var hangsUp = new CancellationTokenSource();
        var call = app.RunHourlyJobsAsync(cancellationToken: hangsUp.Token);
        await slow.Started.WaitAsync(Cancel);
        await hangsUp.CancelAsync();
        // Before the call is awaited: the test server lets go of it only when the job is done.
        slow.LetFinish();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await slow.Finished.WaitAsync(TimeSpan.FromSeconds(10), Cancel);
    }

    private sealed class FailingJob : IHourlyJob
    {
        public string Name => "failing";
        public Task RunAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("broken");
    }

    [Fact]
    public async Task Of_many_that_take_a_lease_at_once_one_gets_it()
    {
        await using var app = await platform.AppAsync();
        for (var round = 0; round < 40; round++)
        {
            var name = $"job{round}";
            var taken = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => app.InDbAsync(db => JobLease.TakeAsync(db, name, app.Clock.Now)), Cancel)));
            Assert.Single(taken, until => until is not null);
        }
    }

    /// <summary>
    /// Its first run waits, when asked to, until the test lets it finish: no test here depends on time.
    /// Only the first, so that a second one that should not be there fails the test and does not hang it.
    /// </summary>
    private sealed class CountingJob(bool waits = false) : IHourlyJob
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _mayFinish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _runs;

        public int Runs => _runs;
        public Task Started => _started.Task;
        public Task Finished => _finished.Task;
        public string Name => "counting";

        public void LetFinish() => _mayFinish.TrySetResult();

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var isFirst = Interlocked.Increment(ref _runs) == 1;
            _started.TrySetResult();
            if (waits && isFirst)
                await _mayFinish.Task.WaitAsync(cancellationToken);
            _finished.TrySetResult();
        }
    }
}
