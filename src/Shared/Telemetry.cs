using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Fff.Platform.Shared;

public static class Telemetry
{
    public static void AddTelemetry(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Logging.AddConsole(options => options.FormatterName = MaskedConsoleFormatter.FormatterName)
            .AddConsoleFormatter<MaskedConsoleFormatter, ConsoleFormatterOptions>();

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("fff-platform"))
            .WithLogging(logging => logging.AddProcessor(new MaskLogs()), options => options.IncludeFormattedMessage = true)
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddNpgsqlInstrumentation()
                .AddMeter("fff.*"))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddProcessor(new MaskTraces()));

        // The exporter reads the standard OTEL_EXPORTER_OTLP_* settings itself. Without an endpoint
        // nothing is exported, and the console has the logs.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            telemetry.UseOtlpExporter();
    }
}

public sealed class MaskLogs : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord record)
    {
        List<KeyValuePair<string, object?>> attributes =
            [.. (record.Attributes ?? []).Select(a => KeyValuePair.Create(a.Key, Masking.MaskValue(a.Value)))];

        // The exporter would write the exception as it is, so it goes as masked attributes instead.
        if (record.Exception is { } exception)
        {
            attributes.Add(new("exception.type", exception.GetType().FullName));
            attributes.Add(new("exception.message", Masking.Mask(exception.Message)));
            attributes.Add(new("exception.stacktrace", Masking.Mask(exception.ToString())));
            record.Exception = null;
        }

        record.Attributes = attributes;
        record.FormattedMessage = record.FormattedMessage is { } message ? Masking.Mask(message) : null;
        record.Body = record.Body is { } body ? Masking.Mask(body) : null;
    }
}

public sealed class MaskTraces : BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        // An event cannot be changed afterwards, and Npgsql writes database errors as events. A span
        // whose event would need masking is not exported; the error itself is in the logs.
        if (activity.Events.SelectMany(e => e.Tags).Any(tag => tag.Value?.ToString() is { } text && Masking.Mask(text) != text))
            activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;

        foreach (var (key, value) in activity.TagObjects.ToList())
            activity.SetTag(key, key switch
            {
                // The visitor's IP address is personal data, and a query string can hold anything.
                "url.query" or "client.address" or "network.peer.address" => null,
                "url.full" => Masking.MaskValue(value?.ToString()?.Split('?')[0]),
                _ => Masking.MaskValue(value),
            });

        if (activity.StatusDescription is { } description)
            activity.SetStatus(activity.Status, Masking.Mask(description));
    }
}

/// <summary>One masked line per event: the host collects the console too.</summary>
public sealed class MaskedConsoleFormatter(TimeProvider time) : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "masked";

    public override void Write<TState>(in LogEntry<TState> entry, IExternalScopeProvider? scopes, TextWriter writer)
    {
        var now = time.GetUtcNow();
        writer.WriteLine(Masking.Mask($"{now:O} {entry.LogLevel} {entry.Category}: {entry.Formatter(entry.State, entry.Exception)} {entry.Exception}").TrimEnd().ReplaceLineEndings(" | "));
    }
}
