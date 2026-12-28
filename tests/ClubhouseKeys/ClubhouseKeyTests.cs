using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Fff.Platform.ClubhouseKeys;
using Fff.Platform.ClubhouseKeys.Core;
using Fff.Platform.ClubhouseKeys.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Tests.ClubhouseKeys;

public sealed class ClubhouseKeyTests(PlatformFixture platform)
{
    /// <summary>Made with the old API's code. Another tag would give every member who has a key a second one.</summary>
    private const string NilsTag = "floda-forsfarare-2027-m8ee72dbc23f7";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static async Task OrderAsync(TestApp app, int season, params string[] addresses)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IClubhouseKeys>().OrderAsync(addresses, season, "FFF-00000001", Cancel);
    }

    private static async Task CreateDueAsync(TestApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IClubhouseKeys>().CreateDueAsync();
    }

    private static Task<List<ClubhouseKey>> KeysAsync(TestApp app) => app.InDbAsync(db => db.Set<ClubhouseKey>().OrderBy(key => key.Address).ToListAsync(Cancel));

    [Fact]
    public async Task One_key_per_address_and_season_however_often_it_is_ordered()
    {
        await using var app = await platform.AppAsync();
        await OrderAsync(app, 2027, "nils@example.com", "Nils@Example.com", "maja@example.com");
        await CreateDueAsync(app);
        await OrderAsync(app, 2027, "nils@example.com");
        await CreateDueAsync(app);

        Assert.Equal(["maja@example.com", "nils@example.com"], app.Service<FakeDoorSystem>().Keys.Select(key => key.Address).Order());
        Assert.Contains(app.Service<FakeDoorSystem>().Keys, key => key.Tag == NilsTag);
        Assert.All(await KeysAsync(app), key => Assert.Equal($"id-{key.Tag}", key.ParakeyId));
    }

    [Fact]
    public async Task Many_passes_at_once_create_each_key_once()
    {
        await using var app = await platform.AppAsync();
        await OrderAsync(app, 2027, [.. Enumerable.Range(0, 12).Select(i => $"member{i}@example.com")]);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CreateDueAsync(app)));
        Assert.Equal(12, app.Service<FakeDoorSystem>().Keys.Select(key => key.Tag).Distinct().Count());
        Assert.Equal(12, app.Service<FakeDoorSystem>().Keys.Count);
    }

    [Fact]
    public async Task A_key_that_failed_is_tried_again_at_once_and_then_every_hour()
    {
        await using var app = await platform.AppAsync();
        var door = app.Service<FakeDoorSystem>();
        await OrderAsync(app, 2027, "nils@example.com");
        door.Failures = 3;
        await CreateDueAsync(app);
        Assert.Equal((2, null), (Assert.Single(await KeysAsync(app)).Attempts, (await KeysAsync(app))[0].AlertedAt));

        app.Clock.Now += TimeSpan.FromHours(1);
        await app.RunHourlyJobsAsync();
        Assert.NotNull((await KeysAsync(app))[0].AlertedAt);
        app.Clock.Now += TimeSpan.FromHours(1);
        await app.RunHourlyJobsAsync();
        Assert.NotNull((await KeysAsync(app))[0].ParakeyId);
        Assert.Single(door.Keys);
    }

    [Fact]
    public async Task The_alert_says_that_the_job_keeps_trying_and_to_make_no_key_by_hand()
    {
        var log = new LogLines();
        await using var app = await platform.AppAsync(host => host.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(log)));
        app.Service<FakeDoorSystem>().Failures = 3;
        await OrderAsync(app, 2027, "nils@example.com");
        await CreateDueAsync(app);
        app.Clock.Now += TimeSpan.FromHours(1);
        await app.RunHourlyJobsAsync();

        var alert = Assert.Single(log.Lines, line => line.Contains("may not have been created"));
        Assert.Contains("keeps trying every hour", alert);
        Assert.Contains("make no key by hand", alert);
    }

    [Fact]
    public async Task A_key_ordered_again_is_made_again_if_it_was_removed_in_Parakey()
    {
        await using var app = await platform.AppAsync();
        var door = app.Service<FakeDoorSystem>();
        await OrderAsync(app, 2027, "nils@example.com");
        await CreateDueAsync(app);
        door.Keys.Clear();
        await OrderAsync(app, 2027, "nils@example.com");
        await CreateDueAsync(app);

        Assert.Equal(NilsTag, Assert.Single(door.Keys).Tag);
        Assert.NotNull(Assert.Single(await KeysAsync(app)).ParakeyId);
    }

    [Fact]
    public async Task A_key_whose_answer_was_lost_is_found_and_not_made_twice()
    {
        await using var app = await platform.AppAsync();
        app.Service<FakeDoorSystem>().LosesAnswers = true;
        await OrderAsync(app, 2027, "nils@example.com");
        await CreateDueAsync(app);
        Assert.Single(app.Service<FakeDoorSystem>().Keys);
        Assert.NotNull(Assert.Single(await KeysAsync(app)).ParakeyId);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("someone@example.com, Nils@Example.com", 1)]
    [InlineData("everyone", 2)]
    public async Task Only_allowed_addresses_get_a_key(string allowed, int keys)
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("ClubhouseKeys:AllowedEmails", allowed));
        await OrderAsync(app, 2027, "nils@example.com", "maja@example.com");
        await CreateDueAsync(app);
        await app.RunHourlyJobsAsync();
        Assert.Equal(keys, app.Service<FakeDoorSystem>().Keys.Count);
        Assert.All((await KeysAsync(app)).Where(key => key.ParakeyId is null), key => Assert.Equal(0, key.Attempts));
    }

    [Fact]
    public async Task A_season_that_is_over_gets_no_keys_and_is_forgotten_a_year_later()
    {
        await using var app = await platform.AppAsync();
        await OrderAsync(app, 2027, "nils@example.com");
        app.Clock.Now = new(2028, 12, 1, 12, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        Assert.Empty(app.Service<FakeDoorSystem>().Keys);
        Assert.Single(await KeysAsync(app));
        app.Clock.Now = new(2029, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        Assert.Empty(await KeysAsync(app));
    }

    [Fact]
    public async Task Parakey_is_asked_as_its_api_wants()
    {
        var key = await NilsKeyAsync(2027);
        List<(HttpRequestMessage Request, string? Body)> calls = [];
        using var http = Http(async request =>
        {
            calls.Add((request, request.Content is null ? null : await request.Content.ReadAsStringAsync()));
            return Json(request.Method == HttpMethod.Get ? """[{"id":"other","aliasTag":"floda-forsfarare-2026-m8ee72dbc23f7"}]""" : """{"access-key":{"id":"key-1"}}""");
        });
        var parakey = Door(http);

        Assert.Null(await parakey.FindAsync(key, Cancel));
        Assert.Equal("key-1", await parakey.CreateAsync(key, Cancel));
        Assert.Equal("https://api.parakey.co/access-keys?domainId=domain&accessId=access-2027&email=nils%40example.com", calls[0].Request.RequestUri!.AbsoluteUri);
        Assert.Equal("https://api.parakey.co/access-keys/create", calls[1].Request.RequestUri!.AbsoluteUri);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(calls[1].Body!), JsonNode.Parse(
            $$$"""{"input":{"access":{"id":"access-2027"},"user":{"email":"nils@example.com"},"aliasTag":"{{{NilsTag}}}"},"options":{"sendPush":true}}""")));
    }

    [Theory]
    [InlineData("""[{"id":"key-1","aliasTag":"floda-forsfarare-2027-m8ee72dbc23f7"}]""")]
    [InlineData("""{"items":[{"id":"key-1","aliasTag":"floda-forsfarare-2027-m8ee72dbc23f7"}]}""")]
    public async Task A_key_is_found_by_its_tag(string answer)
    {
        using var http = Http(_ => Task.FromResult(Json(answer)));
        Assert.Equal("key-1", await Door(http).FindAsync(await NilsKeyAsync(2027), Cancel));
    }

    [Theory]
    [InlineData("""{"surprise":true}""")]
    [InlineData("<html>")]
    public async Task A_list_that_cannot_be_read_is_not_taken_for_no_key(string answer)
    {
        using var http = Http(_ => Task.FromResult(Json(answer)));
        await Assert.ThrowsAsync<HttpRequestException>(async () => await Door(http).FindAsync(await NilsKeyAsync(2027), Cancel));
    }

    [Fact]
    public async Task A_refusal_says_why_and_nothing_else()
    {
        using var http = Http(_ => Task.FromResult(Json("""{"message":"Forbidden","user":{"name":"Nils"},"phone":"0701740605"}""", HttpStatusCode.BadRequest)));
        var refusal = await Assert.ThrowsAsync<HttpRequestException>(async () => await Door(http).CreateAsync(await NilsKeyAsync(2027), Cancel));
        Assert.Equal("Parakey would not create a key (400) message=Forbidden", refusal.Message);
    }

    [Fact]
    public async Task A_season_without_an_access_is_told_by_name()
    {
        using var http = Http(_ => throw new InvalidOperationException("must not be called"));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Door(http).FindAsync(await NilsKeyAsync(2028), Cancel));
        Assert.Contains("season 2028", failure.Message);
    }

    [Fact]
    public async Task A_blank_access_stops_the_start()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("ExternalServices:Fake", "false").UseSetting("Parakey:Accesses:2027", " "));
        Assert.Contains("Parakey:Accesses", Assert.ThrowsAny<Exception>(() => app.CreateClient()).ToString());
    }

    private async Task<ClubhouseKey> NilsKeyAsync(int season)
    {
        await using var app = await platform.AppAsync();
        await OrderAsync(app, season, "nils@example.com");
        return Assert.Single(await KeysAsync(app));
    }

    private sealed class LogLines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }

    private static HttpClient Http(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) => new(new StubHandler(answer)) { BaseAddress = new("https://api.parakey.co/") };

    private static Parakey Door(HttpClient http) => new(http, Options.Create(new ParakeyOptions { Token = "token", DomainId = "domain", Accesses = { ["2027"] = "access-2027" } }));

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
