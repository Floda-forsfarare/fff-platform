using System.ComponentModel.DataAnnotations;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Shared;

namespace Fff.Platform.Mail;

public sealed class MailOptions
{
    /// <summary>"Name &lt;address&gt;", on a domain verified at the provider.</summary>
    [Required] public string From { get; init; } = "";

    /// <summary>The board's address: replies go there.</summary>
    [Required, EmailAddress] public string ReplyTo { get; init; } = "";
}

public static class MailModule
{
    public static void AddMail(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<MailOptions>("Mail");
        builder.Services.AddSingleton<MailTelemetry>()
            .AddSingleton<UnfinishedMail>()
            .AddHostedService(services => services.GetRequiredService<UnfinishedMail>())
            .AddScoped<SendDueMail>()
            .AddScoped<IMailbox, Mailbox>()
            .AddScoped<IHourlyJob, MailJob>();

        if (builder.UsesFakes())
        {
            builder.Services.AddSingleton<FakeMailer>().AddSingleton<IMailer>(services => services.GetRequiredService<FakeMailer>());
            return;
        }
        builder.AddValidatedOptions<ResendOptions>("Resend");
        builder.Services.AddHttpClient<IMailer, ResendMailer>(http => http.Timeout = TimeSpan.FromSeconds(15));
    }
}
