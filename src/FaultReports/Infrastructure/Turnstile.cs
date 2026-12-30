using System.Text.Json;
using System.Text.Json.Serialization;
using Fff.Platform.FaultReports.Core;
using Microsoft.Extensions.Options;

namespace Fff.Platform.FaultReports.Infrastructure;

public sealed class Turnstile(HttpClient http, IOptions<FaultReportServiceOptions> options, ILogger<Turnstile> logger) : ICaptcha
{
    public async Task<bool> PassesAsync(string? token, string visitorAddress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token))
            return false;
        try
        {
            using var response = await http.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", new FormUrlEncodedContent(
            [
                new("secret", options.Value.TurnstileSecret), new("response", token), new("remoteip", visitorAddress),
            ]), cancellationToken);
            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync(TurnstileJson.Default.TurnstileAnswer, cancellationToken) is { Success: true };
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogError(exception, "The robot check could not be made");
            return false;
        }
    }
}

internal sealed record TurnstileAnswer(bool Success);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TurnstileAnswer))]
internal sealed partial class TurnstileJson : JsonSerializerContext;
