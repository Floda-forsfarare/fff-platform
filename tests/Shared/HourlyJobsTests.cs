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

    private sealed class FailingJob : IHourlyJob
    {
        public string Name => "failing";
        public Task RunAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("broken");
    }

    private sealed class CountingJob : IHourlyJob
    {
        public int Runs { get; private set; }
        public string Name => "counting";

        public Task RunAsync(CancellationToken cancellationToken)
        {
            Runs++;
            return Task.CompletedTask;
        }
    }
}
