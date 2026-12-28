using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Fff.Platform.Shared;

public sealed class SiteOptions
{
    /// <summary>The sites whose pages may call the API from a browser.</summary>
    [Required, MinLength(1)] public string[] Origins { get; init; } = [];

    /// <summary>This API's own public address, which links in mails are built on.</summary>
    [Required, Url] public string ApiUrl { get; init; } = "";
}

/// <summary>What the forms anyone can send have in common: which sites may, and how often.</summary>
public static class PublicForms
{
    public const string RateLimit = "public-forms";
    private const int PerMinute = 10;

    public static void AddPublicForms(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<SiteOptions>("Site");
        builder.Services.AddCors();
        builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
            .Configure<Microsoft.Extensions.Options.IOptions<SiteOptions>>((cors, site) => cors.AddDefaultPolicy(policy => policy
                .WithOrigins(site.Value.Origins).WithMethods("GET", "POST").WithHeaders("Content-Type").AllowCredentials()));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) => await context.HttpContext.Response.WriteAsJsonAsync(
                new ErrorResponse("too_many_attempts", ["För många försök. Vänta en minut och försök igen."]),
                SharedJson.Default.ErrorResponse, cancellationToken: cancellationToken);
            // Per form and visitor, so reports and signups do not use up each other's attempts.
            options.AddPolicy(RateLimit, context => PerVisitor((context.GetEndpoint()?.DisplayName, VisitorAddress(context))));
        });
    }

    public static RateLimitPartition<TKey> PerVisitor<TKey>(TKey key) => RateLimitPartition.GetFixedWindowLimiter(
        key, _ => new FixedWindowRateLimiterOptions { PermitLimit = PerMinute, Window = TimeSpan.FromMinutes(1) });

    public static string VisitorAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "";
}
