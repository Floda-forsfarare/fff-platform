using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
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

public sealed record PasswordLoginRequest(string? Email, string? Password)
{
    public override string ToString() => nameof(PasswordLoginRequest);
}

public sealed record PasswordRequest(string? Password)
{
    public override string ToString() => nameof(PasswordRequest);
}

public sealed record SecondFactorRequest(string? Code)
{
    public override string ToString() => nameof(SecondFactorRequest);
}

/// <param name="Uri">For the app: show it as a QR code.</param>
public sealed record AuthenticatorResponse(string Key, string Uri)
{
    public override string ToString() => nameof(AuthenticatorResponse);
}

/// <param name="RecoveryCodes">To show once. After "/second-factor" only when the last one was used, otherwise empty.</param>
public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes)
{
    public override string ToString() => nameof(RecoveryCodesResponse);
}

/// <param name="Role">"member" or "board": what the account may do now.</param>
/// <param name="SecondFactor">"not_needed", "set_up", "enter_code" or "done". Someone on the board is only a member until it is done.</param>
/// <param name="People">The members the account acts for: oneself, and children without an address of their own.</param>
public sealed record MeResponse(string Email, string Role, string SecondFactor, bool HasPassword, IReadOnlyList<MeResponse.Person> People)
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

        login.MapPost("", async (LoginRequest request, SignIn signIn, HttpContext context, TimeProvider time, CancellationToken cancellationToken) =>
            await StartSessionAsync(await signIn.WithCodeAsync(request.Email, request.Code, cancellationToken), SignInMethod.Code, context, time))
            .Produces(StatusCodes.Status204NoContent).Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        login.MapPost("/password", async (PasswordLoginRequest request, SignIn signIn, HttpContext context, TimeProvider time, CancellationToken cancellationToken) =>
            await StartSessionAsync(await signIn.WithPasswordAsync(request.Email, request.Password, cancellationToken), SignInMethod.Password, context, time))
            .Produces(StatusCodes.Status204NoContent).Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        // A page to go to, not to call: it sends the browser on to Google.
        login.MapGet("/google", GoogleLogin.StartAsync)
            .Produces(StatusCodes.Status302Found).Produces<ErrorResponse>(StatusCodes.Status404NotFound).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        // Open, so that signing out works also when the session is over.
        api.MapPost("/logout", async (HttpContext context, EndSessions endSessions) =>
        {
            await Session.EndAsync(context, endSessions);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent).AllowAnonymous();

        var me = api.MapGroup("/me").RequireAuthorization().WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));

        me.MapGet("", (HttpContext context) =>
        {
            var signedIn = context.SignedIn();
            return new MeResponse(
                signedIn.Access.Address, signedIn.Role is Role.Board ? "board" : "member",
                signedIn.SecondFactor switch
                {
                    SecondFactorState.NotNeeded => "not_needed",
                    SecondFactorState.SetUp => "set_up",
                    SecondFactorState.EnterCode => "enter_code",
                    SecondFactorState.Done => "done",
                    _ => throw new InvalidOperationException("Unknown state"),
                },
                signedIn.Account.PasswordHash is not null,
                [.. signedIn.Access.People.Select(p => new MeResponse.Person(p.Id, p.FirstName, p.LastName))]);
        }).Produces<MeResponse>().Produces<ErrorResponse>(StatusCodes.Status401Unauthorized);

        me.MapPost("/password", async (PasswordRequest request, SetPassword setPassword, HttpContext context, TimeProvider time) =>
        {
            var signedIn = context.SignedIn();
            if (await setPassword.RunAsync(signedIn.Account, request.Password, signedIn.Proof(time.GetUtcNow())) is { } failure)
                return failure.ToHttp();
            await Session.RestartAsync(context, signedIn, signedIn.SecondFactor is SecondFactorState.Done);
            return Results.NoContent();
        })
            .Produces(StatusCodes.Status204NoContent).Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ErrorResponse>(StatusCodes.Status401Unauthorized).Produces<ErrorResponse>(StatusCodes.Status403Forbidden);

        me.MapPost("/authenticator", async (SecondFactor secondFactor, HttpContext context, TimeProvider time) =>
        {
            var signedIn = context.SignedIn();
            var result = await secondFactor.StartAsync(signedIn.Account, signedIn.SecondFactor, signedIn.Proof(time.GetUtcNow()));
            if (result is not AuthenticatorSetup setup)
                return result is Failure failure ? failure.ToHttp() : throw new InvalidOperationException("Unknown result");
            await Session.RestartAsync(context, signedIn, signedIn.SecondFactor is SecondFactorState.Done);
            return Results.Ok(new AuthenticatorResponse(setup.Key, setup.Uri));
        })
            .Produces<AuthenticatorResponse>().Produces<ErrorResponse>(StatusCodes.Status401Unauthorized).Produces<ErrorResponse>(StatusCodes.Status403Forbidden);

        me.MapPost("/authenticator/confirm", async (SecondFactorRequest request, SecondFactor secondFactor, HttpContext context, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var signedIn = context.SignedIn();
            var result = await secondFactor.ConfirmAsync(signedIn.Account, signedIn.SecondFactor, signedIn.Proof(time.GetUtcNow()), request.Code, cancellationToken);
            if (result is not RecoveryCodes codes)
                return result is Failure failure ? failure.ToHttp() : throw new InvalidOperationException("Unknown result");
            await Session.RestartAsync(context, signedIn, secondFactorDone: true);
            return Results.Ok(new RecoveryCodesResponse(codes.Codes));
        })
            .RequireRateLimiting(PublicForms.RateLimit)
            .Produces<RecoveryCodesResponse>().Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        me.MapPost("/second-factor", async (SecondFactorRequest request, SecondFactor secondFactor, HttpContext context, CancellationToken cancellationToken) =>
        {
            var signedIn = context.SignedIn();
            var result = await secondFactor.EnterAsync(signedIn.Account, signedIn.SecondFactor, request.Code, cancellationToken);
            if (result is not RecoveryCodes codes)
                return result is Failure failure ? failure.ToHttp() : throw new InvalidOperationException("Unknown result");
            await Session.RestartAsync(context, signedIn, secondFactorDone: true);
            return Results.Ok(new RecoveryCodesResponse(codes.Codes));
        })
            .RequireRateLimiting(PublicForms.RateLimit)
            .Produces<RecoveryCodesResponse>().Produces<ErrorResponse>(StatusCodes.Status400BadRequest).Produces<ErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden).Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> StartSessionAsync(Result<Account> result, SignInMethod by, HttpContext context, TimeProvider time)
    {
        if (result is not Account account)
            return result is Failure failure ? failure.ToHttp() : throw new InvalidOperationException("Unknown result");
        await Session.StartAsync(context, account, time.GetUtcNow(), by);
        return Results.NoContent();
    }
}
