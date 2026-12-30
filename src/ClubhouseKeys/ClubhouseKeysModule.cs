using System.ComponentModel.DataAnnotations;
using Fff.Platform.ClubhouseKeys.Core;
using Fff.Platform.ClubhouseKeys.Infrastructure;
using Fff.Platform.Shared;

namespace Fff.Platform.ClubhouseKeys;

public sealed class ClubhouseKeysOptions
{
    /// <summary>
    /// Who can get a key: addresses separated by commas, or "everyone", which is a decision to launch.
    /// Empty is nobody. Otherwise a made-up signup creates a real key to a real door.
    /// </summary>
    public string AllowedEmails { get; init; } = "";

    public bool AllowsEveryone => AllowedEmails.Trim() == "everyone";

    public string[] AllowedAddresses => AllowedEmails.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

public sealed class ParakeyOptions
{
    [Required] public string Token { get; init; } = "";
    [Required] public string DomainId { get; init; } = "";
    /// <summary>The id of each season's access, "Medlemmar 2027", by year. A new one is made every autumn.</summary>
    [MinLength(1)] public Dictionary<string, string> Accesses { get; init; } = [];
}

public static class ClubhouseKeysModule
{
    public static void AddClubhouseKeys(this WebApplicationBuilder builder)
    {
        builder.AddValidatedOptions<ClubhouseKeysOptions>("ClubhouseKeys");
        builder.Services.AddSingleton<ClubhouseKeysTelemetry>()
            .AddScoped<IClubhouseKeys, ClubhouseKeyOrders>()
            .AddScoped<CreateDueKeys>()
            .AddScoped<IHourlyJob, ClubhouseKeysJob>();

        if (builder.UsesFakes())
        {
            builder.Services.AddSingleton<FakeDoorSystem>().AddSingleton<IDoorSystem>(services => services.GetRequiredService<FakeDoorSystem>());
            return;
        }
        builder.AddValidatedOptions<ParakeyOptions>("Parakey");
        builder.Services.AddOptions<ParakeyOptions>().Validate(parakey => !parakey.Accesses.Values.Any(string.IsNullOrWhiteSpace), "Parakey:Accesses has a season without an id");
        builder.Services.AddHttpClient<IDoorSystem, Parakey>((services, http) =>
        {
            http.BaseAddress = new("https://api.parakey.co/");
            http.DefaultRequestHeaders.Add("Access-Token", services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ParakeyOptions>>().Value.Token);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
    }
}
