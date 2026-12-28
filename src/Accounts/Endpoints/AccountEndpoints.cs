using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Fff.Platform.Accounts.Endpoints;

public sealed record LoginCodeRequest(string? Email)
{
    public override string ToString() => nameof(LoginCodeRequest);
}

public sealed record LoginRequest(string? Email, string? Code)
{
    public override string ToString() => nameof(LoginRequest);
}

/// <param name="Role">"member" or "board".</param>
/// <param name="People">The members the account acts for: oneself, and children without an address of their own.</param>
public sealed record MeResponse(string Email, string Role, IReadOnlyList<MeResponse.Person> People)
{
    public sealed record Person(Guid Id, string FirstName, string LastName)
    {
        public override string ToString() => nameof(Person);
    }

    public override string ToString() => nameof(MeResponse);
}

public static class AccountEndpoints
{
    private const int MaxRequestBytes = 4 * 1024;

    public static void Map(IEndpointRouteBuilder api)
    {
        // JSON only, which is what keeps other sites from sending these with a visitor's cookie.
        var login = api.MapGroup("/login").AllowAnonymous()
            .RequireRateLimiting(PublicForms.RateLimit).WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));

        login.MapPost("/code", async (LoginCodeRequest request, RequestLoginCode requestCode, CancellationToken cancellationToken) =>
            await requestCode.RunAsync(request.Email, cancellationToken) is { } failure ? failure.ToHttp() : Results.NoContent())
            .Produces(StatusCodes.Status204NoContent).Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        login.MapPost("", async (LoginRequest request, SignIn signIn, TimeProvider time, HttpContext context, CancellationToken cancellationToken) =>
        {
            var result = await signIn.WithCodeAsync(request.Email, request.Code, cancellationToken);
            if (result is Failure failure)
                return failure.ToHttp();
            if (result is Account account)
                await Session.StartAsync(context, account, time.GetUtcNow());
            return Results.NoContent();
        })
            .Produces(StatusCodes.Status204NoContent).Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        // Open, so that signing out works also when the session is over.
        api.MapPost("/logout", async (HttpContext context, UserManager<Account> accounts) =>
        {
            await Session.EndAsync(context, accounts);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent).AllowAnonymous();

        api.MapGet("/me", (HttpContext context) =>
        {
            var access = context.AccessOf();
            return new MeResponse(access.Address, access.Role is Role.Board ? "board" : "member", [.. access.People.Select(p => new MeResponse.Person(p.Id, p.FirstName, p.LastName))]);
        }).Produces<MeResponse>().Produces<ErrorResponse>(StatusCodes.Status401Unauthorized);
    }
}
