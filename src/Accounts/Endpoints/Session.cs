using System.Globalization;
using System.Security.Claims;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Endpoints;

public sealed record SignedIn(Account Account, Access Access, SecondFactorState SecondFactor, DateTimeOffset At, SignInMethod By)
{
    public ShownProof Proof(DateTimeOffset now) => new(By, now - At);

    /// <summary>What the account may do now: the board has only a member's rights before the second factor.</summary>
    public Role Role => SecondFactor is SecondFactorState.Done ? Access.Role : Role.Member;

    public override string ToString() => $"{nameof(SignedIn)} {Role}";
}

/// <summary>
/// The site's session cookie. It says only which account signed in and when. What that gives is looked
/// up on every request, so who leaves the club or the board loses it at once.
/// </summary>
public static class Session
{
    private const string Stamp = "stamp";
    private const string SignedInAt = "signed_in_at";
    private const string SignedInBy = "signed_in_by";
    private const string SecondFactorDone = "second_factor";

    public static void Configure(CookieAuthenticationOptions cookie)
    {
        // "__Host-" makes the browser refuse it from another subdomain, or without https.
        cookie.Cookie.Name = "__Host-session";
        cookie.Cookie.HttpOnly = true;
        cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        cookie.Cookie.SameSite = SameSiteMode.Lax;
        cookie.ExpireTimeSpan = Access.LongestSession;
        cookie.SlidingExpiration = false;
        cookie.Events.OnValidatePrincipal = ValidateAsync;
        // An API answers with a status, never a login page.
        cookie.Events.OnRedirectToLogin = context => new Failure(FailureKind.NotSignedIn, "not_signed_in", "Du behöver logga in.").ToHttp().ExecuteAsync(context.HttpContext);
        cookie.Events.OnRedirectToAccessDenied = context => new Failure(FailureKind.Refused, "not_allowed", "Du har inte behörighet till det här.").ToHttp().ExecuteAsync(context.HttpContext);
    }

    /// <summary>Starts the current one anew, when a change of the account has ended all of them.</summary>
    public static Task RestartAsync(HttpContext context, SignedIn signedIn, bool secondFactorDone) =>
        StartAsync(context, signedIn.Account, signedIn.At, signedIn.By, secondFactorDone);

    public static Task StartAsync(HttpContext context, Account account, DateTimeOffset signedInAt, SignInMethod by, bool secondFactorDone = false) => context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        PrincipalOf([
            new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(Stamp, account.SecurityStamp!),
            new(SignedInAt, signedInAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            new(SignedInBy, by.ToString()),
            .. secondFactorDone ? [new Claim(SecondFactorDone, "true")] : Array.Empty<Claim>(),
        ]),
        new AuthenticationProperties { IsPersistent = true });

    /// <summary>Who is signed in. Only for endpoints that require login.</summary>
    public static SignedIn SignedIn(this HttpContext context) =>
        context.Features.Get<SignedIn>() ?? throw new InvalidOperationException("Nobody is signed in");

    /// <summary>Also when the session gives nothing just now: the membership may come back, and the session with it.</summary>
    public static async Task EndAsync(HttpContext context, EndSessions endSessions)
    {
        if (context.Features.Get<CookieAccount>() is { } account)
            await endSessions.OfAsync(account.Id, context.RequestAborted);
        await context.SignOutAsync();
    }

    /// <summary>Whose cookie it is, when no logout or other change has ended it.</summary>
    private sealed record CookieAccount(Guid Id);

    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var (services, principal) = (context.HttpContext.RequestServices, context.Principal!);
        var account = await services.GetRequiredService<UserManager<Account>>().GetUserAsync(principal);
        var isCurrent = account is not null && account.SecurityStamp == principal.FindFirstValue(Stamp);
        if (isCurrent)
            context.HttpContext.Features.Set(new CookieAccount(account!.Id));
        var access = isCurrent ? await services.GetRequiredService<AccessRules>().OfAsync(account!.Email!, context.HttpContext.RequestAborted) : null;
        var signedInAt = DateTimeOffset.FromUnixTimeSeconds(long.Parse(principal.FindFirstValue(SignedInAt)!, CultureInfo.InvariantCulture));
        var isKnown = Enum.TryParse<SignInMethod>(principal.FindFirstValue(SignedInBy), out var by);
        if (access is null || !isKnown || services.GetRequiredService<TimeProvider>().GetUtcNow() - signedInAt > access.SessionLength)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        var secondFactor = access.Role is not Role.Board ? SecondFactorState.NotNeeded
            : !account!.TwoFactorEnabled ? SecondFactorState.SetUp
            : principal.HasClaim(SecondFactorDone, "true") ? SecondFactorState.Done : SecondFactorState.EnterCode;
        var signedIn = new SignedIn(account!, access, secondFactor, signedInAt, by);
        context.HttpContext.Features.Set(signedIn);
        context.ReplacePrincipal(PrincipalOf([.. principal.Claims, new(ClaimTypes.Role, signedIn.Role.ToString())]));
    }

    private static ClaimsPrincipal PrincipalOf(IEnumerable<Claim> claims) => new(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
}
