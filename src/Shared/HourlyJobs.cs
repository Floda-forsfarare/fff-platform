using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Shared;

/// <summary>A slice's part of the hourly run. Safe to run twice, also at the same time.</summary>
public interface IHourlyJob
{
    string Name { get; }

    Task RunAsync(CancellationToken cancellationToken);
}

public sealed class JobOptions
{
    /// <summary>What the scheduler proves itself with, as a bearer token.</summary>
    [Required, MinLength(32)] public string Secret { get; init; } = "";
}

public static class HourlyJobs
{
    public static void AddHourlyJobs(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<JobOptions>("Jobs");
        builder.Services.AddSingleton<HourlyJobsTelemetry>();
    }

    public static void MapHourlyJobs(this WebApplication app) => app
        .MapPost("/api/jobs/hourly", async (HttpContext context, IOptions<JobOptions> options, IServiceScopeFactory scopes, HourlyJobsTelemetry telemetry, CancellationToken cancellationToken) =>
        {
            if (!IsScheduler(context.Request.Headers.Authorization.ToString(), options.Value.Secret))
                return Results.Unauthorized();

            string[] names;
            await using (var scope = scopes.CreateAsyncScope())
                names = [.. scope.ServiceProvider.GetServices<IHourlyJob>().Select(job => job.Name)];

            // Each on its own, with its own DbContext: one that fails does not stop the others.
            var failed = 0;
            foreach (var name in names)
            {
                await using var scope = scopes.CreateAsyncScope();
                try
                {
                    await scope.ServiceProvider.GetServices<IHourlyJob>().Single(job => job.Name == name).RunAsync(cancellationToken);
                    telemetry.Ran(name);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    telemetry.Failed(name, exception);
                    failed++;
                }
            }
            return failed == 0 ? Results.Ok() : Results.StatusCode(StatusCodes.Status500InternalServerError);
        })
        .Produces(StatusCodes.Status200OK).Produces(StatusCodes.Status401Unauthorized).Produces(StatusCodes.Status500InternalServerError)
        // The secret is the login.
        .AllowAnonymous();

    private static bool IsScheduler(string authorization, string secret) => CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes(authorization)), SHA256.HashData(Encoding.UTF8.GetBytes($"Bearer {secret}")));
}
