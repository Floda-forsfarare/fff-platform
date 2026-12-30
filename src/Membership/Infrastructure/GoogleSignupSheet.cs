using System.Globalization;
using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Membership.Infrastructure;

public sealed class GoogleSignupSheet(GoogleSheets sheets, IOptions<MembershipServiceOptions> options) : ISignupSheet
{
    /// <summary>The tab's header row, in the order the rows are written. One row per person.</summary>
    public static readonly string[] Columns =
    [
        "Anmäld", "Referens", "Säsong", "Medlemskap", "Huvudkontakt", "Förnamn", "Efternamn", "Födelseår", "E-post", "Mobil", "Målsman", "Målsman kontakt",
        "Paddlingsgrupper", "Tävlingslicens", "Gym", "Gym kr", "Nyckel till", "Summa hushåll kr", "Betald",
    ];

    public Task AppendAsync(Household household, CancellationToken cancellationToken) =>
        sheets.AppendAsync(options.Value.SpreadsheetId, options.Value.Tab, RowsOf(household), cancellationToken);

    public static IReadOnlyList<IReadOnlyList<object>> RowsOf(Household h) => [.. h.InOrder.Select(p => (IReadOnlyList<object>)
    [
        SwedishTime.Local(h.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), h.Reference, h.Season, h.PlanName, YesNo(p.Position == 0),
        p.FirstName, p.LastName, p.BirthYear, p.Email ?? "", p.Phone ?? "", p.GuardianName ?? "", p.GuardianContact ?? "",
        string.Join(", ", p.PaddlingGroups.Select(PaddlingGroup.NameOf)), YesNo(p.CompetitionLicence), YesNo(p.GymPrice is not null),
        p.GymPrice is { } gym ? gym.Kr : "", h.KeyAddressOf(p),
        // On the first row only, so that the column's sum is right.
        p.Position == 0 ? h.Total.Kr : "",
        h.PaidAt is { } paid ? $"Stripe {SwedishTime.Date(paid):yyyy-MM-dd}" : "",
    ])];

    private static string YesNo(bool value) => value ? "Ja" : "Nej";
}
