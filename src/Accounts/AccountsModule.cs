using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography.X509Certificates;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Accounts.Endpoints;
using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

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
            .AddScoped<SignIn>()
            .AddScoped<IHourlyJob, AccountsJob>();

        // The address is the name, and an address may hold any letter.
        builder.Services.AddIdentityCore<Account>(identity => identity.User.AllowedUserNameCharacters = "")
            .AddUserStore<UserOnlyStore<Account, PlatformDbContext, Guid>>();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(Session.Configure);
        // Every endpoint needs a login unless it says otherwise.
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        // In the database, or every restart would sign everyone out.
        var keys = builder.Services.AddDataProtection().SetApplicationName("fff-platform").PersistKeysToDbContext<PlatformDbContext>();
        // It reads the keys when the application starts, which would wait for the database to wake. They are read when first used.
        builder.Services.Remove(builder.Services.Single(service => service.ImplementationType?.Name == "DataProtectionHostedService"));
        if (!builder.UsesFakes())
            builder.AddValidatedOptions<AccountSecrets>("Accounts");
        if (builder.Configuration["Accounts:KeyCertificate"] is { Length: > 0 } certificate)
            keys.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(certificate), password: null));
    }

    public static void MapAccounts(this WebApplication app) => AccountEndpoints.Map(app.MapGroup("/api"));
}
