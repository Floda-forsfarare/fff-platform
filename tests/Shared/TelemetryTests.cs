using System.Collections.Concurrent;
using System.Diagnostics;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Fff.Platform.Tests.Shared;

public sealed class TelemetryTests(PlatformFixture platform)
{
    // Test numbers and addresses that belong to nobody.
    private const string Pnr = "19900101-2385";
    private const string Email = "nobody@example.com";

    [Theory]
    [InlineData("pnr 199001012385 end", "pnr [personnummer] end")]
    [InlineData("pnr 900101-2385", "pnr [personnummer]")]
    [InlineData("to <nobody@example.com>: refused", "to <[email]>: refused")]
    [InlineData("/keys/nobody%40example.com/x", "/keys/[email]/x")]
    [InlineData("household 3f2a, 450 kr, 2026-12-28", "household 3f2a, 450 kr, 2026-12-28")]
    public void Personal_data_is_masked_and_the_rest_is_left(string text, string expected) => Assert.Equal(expected, Masking.Mask(text));

    [Fact]
    public void A_list_is_exported_as_its_masked_items() => Assert.Equal("a, [email]", Masking.MaskValue(new[] { "a", Email }));

    [Fact]
    public async Task The_application_exports_no_personal_data_in_logs()
    {
        var exported = new ConcurrentQueue<string>();
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services =>
            services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(new Capture<LogRecord>(r =>
                exported.Enqueue($"{r.Body} {r.FormattedMessage} {r.Exception} {string.Join(' ', r.Attributes ?? [])}"))))));

        app.Services.GetRequiredService<ILogger<TelemetryTests>>()
            .LogError(new InvalidOperationException($"refused {Email}"), "Marker {Who}", Pnr);

        var line = Assert.Single(exported, e => e.Contains("Marker"));
        Assert.DoesNotContain(Pnr, line);
        Assert.DoesNotContain(Email, line);
        Assert.Contains("[personnummer]", line);
        Assert.Contains("[email]", line);
    }

    // The server ends a span after the response is sent, so a slow processor must not fail the test.
    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    public async Task The_application_exports_no_query_string_in_traces(int delayMs)
    {
        var exported = new ConcurrentQueue<string>();
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services =>
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing
                .AddProcessor(new Capture<Activity>(_ => Thread.Sleep(delayMs)))
                .AddProcessor(new Capture<Activity>(a => exported.Enqueue(string.Join(' ', a.TagObjects)))))));

        // Listeners are process-wide: spans of other requests reach this processor too.
        await app.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);
        await app.CreateClient().GetAsync($"/health/{Email}?secret=1", TestContext.Current.CancellationToken);

        SpinWait.SpinUntil(() => exported.Any(e => e.Contains("/health/[")), TimeSpan.FromSeconds(10));
        var span = Assert.Single(exported, e => e.Contains("/health/["));
        Assert.DoesNotContain("secret", span);
        Assert.DoesNotContain(Email, span);
    }

    [Fact]
    public void A_span_whose_event_holds_personal_data_is_not_exported()
    {
        using var clean = new Activity("clean") { ActivityTraceFlags = ActivityTraceFlags.Recorded };
        using var dirty = new Activity("dirty") { ActivityTraceFlags = ActivityTraceFlags.Recorded };
        clean.AddEvent(new("exception", tags: new() { ["exception.message"] = "timeout" }));
        dirty.AddEvent(new("exception", tags: new() { ["exception.message"] = $"invalid input: {Email}" }));

        using var mask = new MaskTraces();
        mask.OnEnd(clean);
        mask.OnEnd(dirty);

        Assert.True(clean.Recorded);
        Assert.False(dirty.Recorded);
    }

    [Fact]
    public void The_visitors_ip_address_is_not_exported()
    {
        using var span = new Activity("request");
        span.SetTag("client.address", "192.0.2.1").SetTag("network.peer.address", "192.0.2.1").SetTag("http.route", "/health");

        using var mask = new MaskTraces();
        mask.OnEnd(span);

        Assert.Equal("http.route", Assert.Single(span.TagObjects).Key);
    }

    [Fact]
    public void The_console_is_masked_too()
    {
        using var writer = new StringWriter();
        var entry = new LogEntry<string>(LogLevel.Error, "test", default, $"pnr {Pnr}", new InvalidOperationException($"first\nsecond {Email}"), (state, _) => state);
        new MaskedConsoleFormatter(TimeProvider.System).Write(entry, null, writer);
        Assert.Contains("pnr [personnummer]", writer.ToString());
        Assert.DoesNotContain(Email, writer.ToString());
        Assert.Single(writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed class Capture<T>(Action<T> onEnd) : BaseProcessor<T>
    {
        public override void OnEnd(T data) => onEnd(data);
    }
}
