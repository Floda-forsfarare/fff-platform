using System.ComponentModel.DataAnnotations;
using Fff.Platform.FaultReports.Core;
using Fff.Platform.FaultReports.Endpoints;
using Fff.Platform.FaultReports.Infrastructure;
using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;

namespace Fff.Platform.FaultReports;

public sealed class FaultReportOptions
{
    /// <summary>Who is told of a new report.</summary>
    [Required, RegularExpression(Email.Pattern), MaxLength(Email.MaxLength)] public string NotifyEmail { get; init; } = "";

    public Email NotifyAddress => Email.Parse(NotifyEmail)!;
}

public sealed class FaultReportServiceOptions
{
    [Required] public string SpreadsheetId { get; init; } = "";
    [Required] public string Tab { get; init; } = "";
    [Required] public string TurnstileSecret { get; init; } = "";
    /// <summary>R2's S3 address: https://&lt;account&gt;.eu.r2.cloudflarestorage.com for a bucket in the EU.</summary>
    [Required, Url] public string PhotoServiceUrl { get; init; } = "";
    [Required] public string PhotoBucket { get; init; } = "";
    [Required] public string PhotoAccessKeyId { get; init; } = "";
    [Required] public string PhotoSecretAccessKey { get; init; } = "";
}

public static class FaultReportsModule
{
    public static void AddFaultReports(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<FaultReportOptions>("FaultReports");
        builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.TypeInfoResolverChain.Insert(0, FaultReportsJson.Default));
        builder.Services.AddSingleton<FaultReportsTelemetry>()
            .AddSingleton<IMailTemplate, FaultReportMail>()
            .AddScoped<SubmitFaultReport>()
            .AddScoped<ListFaultReports>()
            .AddScoped<IHourlyJob, FaultReportsJob>();

        if (builder.UsesFakes())
        {
            builder.Services.AddSingleton<FakeFaultReportServices>()
                .AddSingleton<ICaptcha>(services => services.GetRequiredService<FakeFaultReportServices>())
                .AddSingleton<IPhotoStore>(services => services.GetRequiredService<FakeFaultReportServices>())
                .AddSingleton<IFaultReportSheet>(services => services.GetRequiredService<FakeFaultReportServices>());
            return;
        }
        builder.AddValidatedOptions<FaultReportServiceOptions>("FaultReports");
        builder.AddGoogleSheets();
        builder.Services.AddSingleton<IPhotoStore, R2PhotoStore>().AddSingleton<IFaultReportSheet, GoogleFaultReportSheet>();
        builder.Services.AddHttpClient<ICaptcha, Turnstile>(http => http.Timeout = TimeSpan.FromSeconds(5));
    }

    public static void MapFaultReports(this WebApplication app) => FaultReportEndpoints.Map(app.MapGroup("/api/reports").AllowAnonymous());
}
