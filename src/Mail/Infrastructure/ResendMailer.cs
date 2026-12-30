using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fff.Platform.Mail.Core;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Mail.Infrastructure;

public sealed class ResendOptions
{
    [Required] public string ApiKey { get; init; } = "";
}

public sealed class ResendMailer(HttpClient http, IOptions<ResendOptions> resend, IOptions<MailOptions> options, TimeProvider time) : IMailer
{
    public async Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", resend.Value.ApiKey) },
            Content = JsonContent.Create(
                new ResendMail(options.Value.From, [to], mail.Subject, mail.Text, mail.Html, options.Value.ReplyTo,
                    [.. mail.Images.Select(image => new ResendAttachment(image.Content, image.FileName, image.ContentId, image.ContentType))]),
                ResendJson.Default.ResendMail),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return new Sent();

        // The status and the error's name only: its message can quote the address back.
        var name = await ErrorNameAsync(response, cancellationToken);
        var reason = $"Resend {(int)response.StatusCode} {name}".TrimEnd();
        var now = time.GetUtcNow();
        return (name, response.StatusCode) switch
        {
            // The daily quota is a UTC day; the monthly one follows the billing, so look again tomorrow.
            ("daily_quota_exceeded", _) => new Paused(new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero), reason, NeedsPerson: false),
            ("monthly_quota_exceeded", _) => new Paused(now.AddDays(1), reason, NeedsPerson: true),
            ("rate_limit_exceeded", _) => new Paused(now + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1)), reason, NeedsPerson: false),
            // A key or a sender domain that is not set up.
            (_, HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) => new Paused(now.AddHours(1), reason, NeedsPerson: true),
            ("invalid_idempotent_request", _) or (_, HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity) => new Refused(reason),
            _ => new TryLater(reason),
        };
    }

    private static async Task<string?> ErrorNameAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return (await response.Content.ReadFromJsonAsync(ResendJson.Default.ResendError, cancellationToken))?.Name;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record ResendMail(string From, string[] To, string Subject, string Text, string Html, string ReplyTo, ResendAttachment[] Attachments)
{
    public override string ToString() => nameof(ResendMail);
}

internal sealed record ResendAttachment(byte[] Content, string Filename, string ContentId, string ContentType);

internal sealed record ResendError(string? Name);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(ResendMail))]
[JsonSerializable(typeof(ResendError))]
internal sealed partial class ResendJson : JsonSerializerContext;
