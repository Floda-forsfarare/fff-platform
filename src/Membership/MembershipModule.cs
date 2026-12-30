using System.ComponentModel.DataAnnotations;
using Fff.Platform.Mail.Core;
using Fff.Platform.Membership.Core;
using Fff.Platform.Membership.Endpoints;
using Fff.Platform.Membership.Infrastructure;
using Fff.Platform.Shared;

namespace Fff.Platform.Membership;

public sealed class MembershipOptions
{
    /// <summary>Whether anyone can sign up here. Off until it is said.</summary>
    public bool SignupOpen { get; init; }

    /// <summary>32 random bytes in base64. Without it the stored personnummer cannot be opened.</summary>
    [Required, RegularExpression("^[A-Za-z0-9+/]{43}=$", ErrorMessage = "SealingKey must be 32 bytes in base64")]
    public string SealingKey { get; init; } = "";

    /// <summary>The code of the gym's lock. Without it the mail says where members get it.</summary>
    public string? GymCode { get; init; }

    public string? GymBookingUrl { get; init; }
}

public sealed class MembershipServiceOptions
{
    [Required] public string SpreadsheetId { get; init; } = "";
    [Required] public string Tab { get; init; } = "";
}

public sealed class StripeOptions
{
    [Required, RegularExpression("^sk_(test|live)_.+$", ErrorMessage = "SecretKey must be a Stripe secret key")] public string SecretKey { get; init; } = "";
    [Required] public string WebhookSecret { get; init; } = "";
    /// <summary>The site's pages after a payment, and after one that was called off.</summary>
    [Required, Url] public string SuccessUrl { get; init; } = "";
    [Required, Url] public string CancelUrl { get; init; } = "";
}

public static class MembershipModule
{
    public static void AddMembership(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<MembershipOptions>("Membership");
        builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.TypeInfoResolverChain.Insert(0, MembershipJson.Default));
        builder.Services.AddSingleton<MembershipTelemetry>()
            .AddSingleton(PriceList.Club)
            .AddSingleton<PersonnummerSealer>()
            .AddSingleton<SignupAttempts>()
            .AddSingleton<IMailTemplate, ReceiptMail>()
            .AddSingleton<Shop>()
            .AddScoped<IMembers, Members>()
            .AddScoped<StartSignup>()
            .AddScoped<RecordPayment>()
            .AddScoped<IHourlyJob, MembershipJob>();

        if (builder.UsesFakes())
        {
            builder.Services.AddSingleton<FakeMembershipServices>()
                .AddSingleton<IPayments>(services => services.GetRequiredService<FakeMembershipServices>())
                .AddSingleton<ISignupSheet>(services => services.GetRequiredService<FakeMembershipServices>());
            return;
        }
        builder.AddValidatedOptions<MembershipServiceOptions>("Membership");
        builder.AddValidatedOptions<StripeOptions>("Stripe");
        builder.AddGoogleSheets();
        builder.Services.AddSingleton<ISignupSheet, GoogleSignupSheet>();
        builder.Services.AddHttpClient<IPayments, StripePayments>(http => http.Timeout = TimeSpan.FromSeconds(20));
    }

    public static void MapMembership(this WebApplication app) => MembershipEndpoints.Map(app.MapGroup("/api").AllowAnonymous());
}
