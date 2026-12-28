using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Accounts.Endpoints;

/// <summary>Without the whole section, signing in with Google is off.</summary>
public sealed class GoogleLoginOptions
{
    public const string Section = "GoogleLogin";

    [Required] public string ClientId { get; init; } = "";
    [Required] public string ClientSecret { get; init; } = "";

    /// <summary>The site's page that Google's answer ends on, with "?google=ok" or "?google=failed".</summary>
    [Required, Url] public string LoginPage { get; init; } = "";
}

/// <summary>
/// Google only tells which address the visitor has. The account, and what it gives, is found by that
/// address, just as with a mailed code. Nothing from Google is kept.
/// </summary>
public static class GoogleLogin
{
    /// <summary>To be registered with Google, after the API's own address.</summary>
    public const string CallbackPath = "/api/login/google/callback";
    private const string EmailVerified = "email_verified";
    private const string HostedDomain = "hd";

    public static void AddGoogleLogin(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection(GoogleLoginOptions.Section);
        if (!settings.Exists())
            return;
        builder.AddValidatedOptions<GoogleLoginOptions>(GoogleLoginOptions.Section);
        builder.Services.AddAuthentication().AddGoogle(google =>
        {
            google.ClientId = settings[nameof(GoogleLoginOptions.ClientId)] ?? "";
            google.ClientSecret = settings[nameof(GoogleLoginOptions.ClientSecret)] ?? "";
            google.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            google.CallbackPath = CallbackPath;
            // "__Host-", as for the session: another subdomain must not be able to plant one. It needs the path "/".
            google.CorrelationCookie.Name = "__Host-google-";
            google.CorrelationCookie.Path = "/";
            google.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            // The address is all we need: not the name or the picture.
            google.Scope.Clear();
            google.Scope.Add("openid");
            google.Scope.Add("email");
            google.ClaimActions.MapJsonKey(EmailVerified, EmailVerified);
            google.ClaimActions.MapJsonKey(HostedDomain, HostedDomain);
            google.Events = new OAuthEvents { OnTicketReceived = SignInAsync, OnAccessDenied = DenyAsync, OnRemoteFailure = FailAsync };
        });
        // The callback is no endpoint, so the limit for those does not reach it, and each call asks Google.
        builder.Services.Configure<RateLimiterOptions>(limits => limits.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            context.Request.Path == CallbackPath ? PublicForms.PerVisitor($"google {PublicForms.VisitorAddress(context)}") : RateLimitPartition.GetNoLimiter("other")));
    }

    public static async Task<IResult> StartAsync(IAuthenticationSchemeProvider schemes) =>
        await schemes.GetSchemeAsync(GoogleDefaults.AuthenticationScheme) is null
            ? new Failure(FailureKind.NotFound, "google_off", "Det går inte att logga in med Google just nu. Logga in med en kod via mejl.").ToHttp()
            : Results.Challenge(
                // Or whoever is signed in to one account that is no member's could never pick another.
                new GoogleChallengeProperties { Prompt = "select_account" }, [GoogleDefaults.AuthenticationScheme]);

    private static async Task SignInAsync(TicketReceivedContext context)
    {
        var (services, principal) = (context.HttpContext.RequestServices, context.Principal!);
        var isVerified = bool.TryParse(principal.FindFirstValue(EmailVerified), out var verified) && verified;
        var address = principal.FindFirstValue(ClaimTypes.Email);
        // Google vouches for the mailbox today only for Gmail and the domains it runs ("hd"). For others,
        // "verified" may be years old, and the address may have changed hands since.
        var isGoogles = principal.HasClaim(claim => claim.Type == HostedDomain)
            || address?.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) is true;
        // Only ASCII: some other letters become ASCII in lower case, and so another's address.
        var result = await services.GetRequiredService<SignIn>()
            .WithShownAddressAsync(isVerified && isGoogles && Ascii.IsValid(address) ? address : null, context.HttpContext.RequestAborted);
        if (result is Account account)
            await Session.StartAsync(context.HttpContext, account, services.GetRequiredService<TimeProvider>().GetUtcNow(), SignInMethod.OtherService);
        // Or the handler would make a session of its own from what Google said.
        context.HandleResponse();
        Return(context.HttpContext, result is Account);
    }

    private static Task DenyAsync(AccessDeniedContext context)
    {
        context.HttpContext.RequestServices.GetRequiredService<AccountsTelemetry>().Login("google_denied");
        context.HandleResponse();
        Return(context.HttpContext, signedIn: false);
        return Task.CompletedTask;
    }

    /// <summary>The answer was not to a question this browser asked, or Google or our settings for it are at fault.</summary>
    private static Task FailAsync(RemoteFailureContext context)
    {
        context.HttpContext.RequestServices.GetRequiredService<AccountsTelemetry>().GoogleFailed(context.Failure);
        context.HandleResponse();
        Return(context.HttpContext, signedIn: false);
        return Task.CompletedTask;
    }

    private static void Return(HttpContext context, bool signedIn) => context.Response.Redirect(
        $"{context.RequestServices.GetRequiredService<IOptions<GoogleLoginOptions>>().Value.LoginPage}?google={(signedIn ? "ok" : "failed")}");
}
