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
        Assert.Equal(1, job.Runs);
        job.LetFinish();
        await first;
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

    /// <summary>Waits, when asked to, until the test lets it finish: no test here depends on time.</summary>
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
            Interlocked.Increment(ref _runs);
            _started.TrySetResult();
            if (waits)
                await _mayFinish.Task.WaitAsync(cancellationToken);
            _finished.TrySetResult();
        }
    }
}
