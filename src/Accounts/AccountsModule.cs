using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography.X509Certificates;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Accounts.Endpoints;
using Fff.Platform.Accounts.Infrastructure;
using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts;

public sealed class AccountOptions
{
    /// <summary>The board's addresses, separated by commas, until there is a page to manage them.</summary>
    public string BoardEmails { get; init; } = "";

    /// <summary>The least time a request for a code takes, so that the time does not tell whether a mail was sent.</summary>
    public TimeSpan LoginAnswerTime { get; init; } = TimeSpan.FromSeconds(2);

    public string[] BoardAddresses => BoardEmails.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

public sealed class AccountSecrets
{
    /// <summary>
    /// A certificate with its private key (PFX without a password, in base64). It encrypts the keys that sign
    /// the sessions, which are in the database: a copy of the database alone must not be enough to sign in.
    /// </summary>
    [Required] public string KeyCertificate { get; init; } = "";

    /// <summary>
    /// The ones before, separated by commas. The keys also encrypt the board's second factors, which are
    /// lost without the certificate they were made under: keep every one for as long as the accounts.
    /// </summary>
    public string PreviousKeyCertificates { get; init; } = "";
}

public static class AccountsModule
{
    public static void AddAccounts(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<AccountOptions>("Accounts");
        builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.TypeInfoResolverChain.Insert(0, AccountsJson.Default));
        builder.Services.AddSingleton<AccountsTelemetry>()
            .AddSingleton<CodeProtector>()
            .AddSingleton<IMailTemplate, LoginCodeMail>()
            .AddScoped<AccessRules>()
            .AddScoped<LoginCodes>()
            .AddScoped<RequestLoginCode>()
            .AddScoped<EndSessions>()
            .AddScoped<AttemptLimits>()
            .AddScoped<SetPassword>()
            .AddScoped<SecondFactor>()
            .AddScoped<SignIn>()
            .AddScoped<IHourlyJob, AccountsJob>();

        // The address is the name, and an address may hold any letter.
        builder.Services.AddIdentityCore<Account>(identity =>
            {
                identity.User.AllowedUserNameCharacters = "";
                identity.Password.RequiredLength = 12;
                identity.Password.RequireDigit = identity.Password.RequireLowercase = identity.Password.RequireUppercase = identity.Password.RequireNonAlphanumeric = false;
            })
            .AddUserStore<AccountStore>()
            .AddPasswordValidator<CommonPasswords>()
            .AddTokenProvider<AuthenticatorTokenProvider<Account>>(TokenOptions.DefaultAuthenticatorProvider);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(Session.Configure);
        builder.AddGoogleLogin();
        // Every endpoint needs a login unless it says otherwise.
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        // In the database, or every restart would sign everyone out.
        var keys = builder.Services.AddDataProtection().SetApplicationName("fff-platform").PersistKeysToDbContext<PlatformDbContext>();
        // It reads the keys when the application starts, which would wait for the database to wake. They are read when first used.
        builder.Services.Remove(builder.Services.Single(service => service.ImplementationType?.Name == "DataProtectionHostedService"));
        if (!builder.UsesFakes())
            builder.AddValidatedOptions<AccountSecrets>("Accounts");
        if (Certificates(nameof(AccountSecrets.KeyCertificate)) is [var current])
            keys.ProtectKeysWithCertificate(current);
        keys.UnprotectKeysWithAnyCertificate(Certificates(nameof(AccountSecrets.PreviousKeyCertificates)));

        X509Certificate2[] Certificates(string setting) =>
            [.. (builder.Configuration[$"Accounts:{setting}"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(pfx => X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(pfx), password: null))];
    }

    public static void MapAccounts(this WebApplication app) => AccountEndpoints.Map(app.MapGroup("/api"));
}
