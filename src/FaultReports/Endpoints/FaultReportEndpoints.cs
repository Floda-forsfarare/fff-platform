using Fff.Platform.FaultReports.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Fff.Platform.FaultReports.Endpoints;

public sealed record FaultReportResponse(string Reference, string What, string Description, DateOnly? ReportedOn, string Status);

public sealed record FaultReportsResponse(IReadOnlyList<FaultReportResponse> Reports);

public sealed record FaultReportCreatedResponse(string Reference);

public static class FaultReportEndpoints
{
    /// <summary>Every photo at its largest, and room for the fields and the form's framing.</summary>
    private const long MaxRequestBytes = FaultReportForm.MaxPhotos * FaultReportForm.MaxPhotoBytes + 64 * 1024;

    public static void Map(RouteGroupBuilder reports)
    {
        reports.MapGet("", async (ListFaultReports list, CancellationToken cancellationToken) => await list.RunAsync(cancellationToken) switch
        {
            Failure failure => failure.ToHttp(),
            IReadOnlyList<SheetReport> rows => Results.Ok(new FaultReportsResponse(
                [.. rows.Select(r => new FaultReportResponse(r.Reference, r.What, r.Description, r.ReportedOn, r.Status))])),
        }).Produces<FaultReportsResponse>().Produces<ErrorResponse>(StatusCodes.Status502BadGateway);

        reports.MapPost("", async (
                HttpContext context, SubmitFaultReport submit, IFormFileCollection photos,
                [FromForm] string? what, [FromForm] string? description, [FromForm] string? name, [FromForm] string? email, [FromForm] string? listed,
                [FromForm(Name = "cf-turnstile-response")] string? captchaToken, CancellationToken cancellationToken) =>
            {
                var result = FaultReportForm.Parse(what, description, name, email, listed, photos.Select(p => new Photo(p.Length, p.OpenReadStream))) switch
                {
                    Failure failure => failure,
                    FaultReportForm form => await submit.RunAsync(form, captchaToken, PublicForms.VisitorAddress(context), cancellationToken),
                };
                return result switch
                {
                    Failure failure => failure.ToHttp(),
                    string reference => Results.Json(new FaultReportCreatedResponse(reference), FaultReportsJson.Default.FaultReportCreatedResponse, statusCode: StatusCodes.Status201Created),
                };
            })
            .Produces<FaultReportCreatedResponse>(StatusCodes.Status201Created)
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ErrorResponse>(StatusCodes.Status413PayloadTooLarge).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            // No cookie means nothing for another site to misuse.
            .DisableAntiforgery()
            .RequireRateLimiting(PublicForms.RateLimit);

        reports.MapGet("/photos/{key:guid}", async (Guid key, HttpContext context, IPhotoStore photos, CancellationToken cancellationToken) =>
        {
            if (await photos.GetAsync(key.ToString(), cancellationToken) is not { ContentType: "image/jpeg" or "image/png" or "image/webp" } photo)
                return Results.NotFound();
            context.Response.Headers.CacheControl = "private, max-age=86400";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            return Results.Stream(photo.Content, photo.ContentType);
        }).Produces(StatusCodes.Status200OK, contentType: "image/jpeg").Produces(StatusCodes.Status404NotFound);
    }
}
