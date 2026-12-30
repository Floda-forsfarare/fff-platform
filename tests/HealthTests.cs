using System.Net;

namespace Fff.Platform.Tests;

public sealed class HealthTests(PlatformFixture platform)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_is_ok_when_the_database_answers()
    {
        await using var app = platform.App();
        var response = await app.CreateClient().GetAsync("/health", Cancel);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_is_503_when_the_database_does_not_answer()
    {
        await using var app = PlatformFixture.App("Host=127.0.0.1;Port=1;Database=none;Username=none");
        var response = await app.CreateClient().GetAsync("/health", Cancel);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task A_missing_connection_string_stops_the_start_and_is_named()
    {
        await using var app = PlatformFixture.App("");
        var error = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains("ConnectionStrings:Database", error.ToString());
    }
}
