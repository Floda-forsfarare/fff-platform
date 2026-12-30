using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Fff.Platform.Membership.Endpoints;

/// <param name="Manual">Always null: payment is by card. The site reads it to choose how to pay.</param>
public sealed record OfferResponse(string Club, int Season, bool Open, IReadOnlyList<PlanResponse> Plans, GymPricesResponse GymKr, string? StadgarUrl, string PrivacyUrl, object? Manual = null);

public sealed record PlanResponse(string Code, string Name, int PriceKr, bool Household, int? BornFrom, int? BornUntil);

public sealed record GymPricesResponse(int Adult, int Junior, int Pensioner);

/// <summary>A form half filled in: a birth year of 0 is one not known yet.</summary>
public sealed record QuoteRequest(string? PlanCode, IReadOnlyList<QuotePersonRequest?>? People);

public sealed record QuotePersonRequest(string? FirstName, string? LastName, int? BirthYear, bool Gym, bool Tavlingslicens);

public sealed record FeeLineResponse(string Label, int AmountKr);

public sealed record QuoteResponse(IReadOnlyList<FeeLineResponse> Lines, int TotalKr);

public sealed record SignupResponse(string Url, int TotalKr);

public static class MembershipEndpoints
{
    private const string Slug = "floda-forsfarare";
    private const int MaxRequestBytes = 64 * 1024;
    private const int MaxText = 200;

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet($"/g/{Slug}/offer", (Shop shop) => OfferOf(shop)).Produces<OfferResponse>();

        api.MapPost($"/g/{Slug}/quote", (QuoteRequest request, Shop shop) => shop.Quote(request.PlanCode, request.People?.Select(PersonOf).ToList() ?? []) switch
        {
            Failure failure => failure.ToHttp(),
            IReadOnlyList<FeeLine> lines => Results.Ok(new QuoteResponse([.. lines.Select(line => new FeeLineResponse(line.Label, line.Amount.Kr))], lines.Total().Kr)),
        })
            .Produces<QuoteResponse>().Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));

        api.MapPost("/signup", async (SignupForm form, StartSignup startSignup, CancellationToken cancellationToken) =>
            form.Slug != Slug
                ? new Failure(FailureKind.NotFound, "unknown_club", "Okänd förening.").ToHttp()
                : await startSignup.RunAsync(form, cancellationToken) switch
                {
                    Failure failure => failure.ToHttp(),
                    StartedCheckout checkout => Results.Ok(new SignupResponse(checkout.Url, checkout.Total.Kr)),
                })
            .Produces<SignupResponse>().Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ErrorResponse>(StatusCodes.Status409Conflict).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests).Produces<ErrorResponse>(StatusCodes.Status502BadGateway)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .RequireRateLimiting(PublicForms.RateLimit);

        // Called by the payment provider, which proves itself with a signature over the raw body.
        api.MapPost("/stripe/webhook", async (HttpRequest request, IPayments payments, RecordPayment recordPayment, MembershipTelemetry telemetry, CancellationToken cancellationToken) =>
        {
            using var reader = new StreamReader(request.Body);
            var paymentEvent = payments.Read(await reader.ReadToEndAsync(cancellationToken), request.Headers["Stripe-Signature"].ToString());
            if (paymentEvent is NotGenuine refused)
            {
                telemetry.WebhookRefused(refused.Reason);
                return Results.BadRequest();
            }
            if (paymentEvent is PaidCheckout paid)
                await recordPayment.RunAsync(paid, cancellationToken);
            return Results.Ok();
        }).Produces(StatusCodes.Status200OK).Produces(StatusCodes.Status400BadRequest)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));
    }

    private static OfferResponse OfferOf(Shop shop)
    {
        var (season, prices) = (shop.Season, shop.Prices);
        return new("Floda Forsfarare", season.Year, shop.IsOpen,
            [.. prices.Plans.Select(plan => new PlanResponse(plan.Code, plan.Name, plan.Price.Kr, plan.IsHousehold, plan.BornFrom(season), plan.BornUntil(season)))],
            new(prices.GymPrice(GymBand.Adult).Kr, prices.GymPrice(GymBand.Junior).Kr, prices.GymPrice(GymBand.Pensioner).Kr),
            StadgarUrl: null, PrivacyUrl: "https://www.flodaforsfarare.se/integritet/");
    }

    private static PricedPerson? PersonOf(QuotePersonRequest? person) =>
        person is null ? null : new(Cut(person.FirstName), Cut(person.LastName), person.BirthYear is > 0 ? person.BirthYear : null, person.Gym, person.Tavlingslicens);

    private static string Cut(string? text) => text is null ? "" : text.Length > MaxText ? text[..MaxText] : text;
}
