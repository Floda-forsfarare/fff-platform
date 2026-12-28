using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fff.Platform.ClubhouseKeys.Core;
using Microsoft.Extensions.Options;

namespace Fff.Platform.ClubhouseKeys.Infrastructure;

/// <summary>
/// One key at a time only. Never Parakey's batch, sync or filter-delete: a loose filter there could
/// delete real members' keys. The address is in the lookup's URL, which must stay out of logs.
/// </summary>
public sealed class Parakey(HttpClient http, IOptions<ParakeyOptions> options) : IDoorSystem
{
    /// <summary>What a refusal may say in a log. The rest of the answer can quote the member's account.</summary>
    private static readonly string[] ReasonFields = ["message", "error", "code", "reason", "detail"];

    public async Task<string?> FindAsync(ClubhouseKey key, CancellationToken cancellationToken)
    {
        var query = $"domainId={Uri.EscapeDataString(options.Value.DomainId)}&accessId={Uri.EscapeDataString(AccessOf(key))}&email={Uri.EscapeDataString(key.Address)}";
        using var response = await http.GetAsync($"access-keys?{query}", cancellationToken);
        var answer = await ReadAsync(response, "look a key up", cancellationToken);
        // An answer we cannot read is not "no key": that would create a second one.
        var keys = answer as JsonArray ?? (answer as JsonObject)?["items"] as JsonArray ?? throw new HttpRequestException("Parakey's list of keys could not be read");
        var existing = keys.OfType<JsonObject>().FirstOrDefault(item => Text(item["aliasTag"]) == key.Tag);
        return existing is null ? null : Text(existing["id"]) ?? throw new HttpRequestException("Parakey's key has no id");
    }

    public async Task<string> CreateAsync(ClubhouseKey key, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["input"] = new JsonObject
            {
                // No dates: they are on the season's access, and Parakey refuses a key with its own.
                ["access"] = new JsonObject { ["id"] = AccessOf(key) },
                ["user"] = new JsonObject { ["email"] = key.Address },
                ["aliasTag"] = key.Tag,
            },
            ["options"] = new JsonObject { ["sendPush"] = true },
        };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("access-keys/create", content, cancellationToken);
        var answer = await ReadAsync(response, "create a key", cancellationToken) as JsonObject;
        // Without an id the next attempt finds the key by its tag.
        return Text(answer?["id"]) ?? Text((answer?["access-key"] as JsonObject)?["id"]) ?? throw new HttpRequestException("Parakey created a key, but its id could not be read");
    }

    private string AccessOf(ClubhouseKey key) =>
        options.Value.Accesses.GetValueOrDefault(key.Season.ToString(CultureInfo.InvariantCulture))
        ?? throw new InvalidOperationException($"Parakey:Accesses has no access for season {key.Season}");

    private static async Task<JsonNode?> ReadAsync(HttpResponseMessage response, string what, CancellationToken cancellationToken)
    {
        JsonNode? answer = null;
        try
        {
            answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (JsonException)
        {
            // Judged by its status below, and by whoever needs something from the body.
        }
        if (response.IsSuccessStatusCode)
            return answer;
        var reasons = answer is JsonObject fields ? ReasonFields.Where(name => Text(fields[name]) is not null).Select(name => $"{name}={Text(fields[name])}") : [];
        throw new HttpRequestException($"Parakey would not {what} ({(int)response.StatusCode}) {string.Join(", ", reasons)}".TrimEnd(), null, response.StatusCode);
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
