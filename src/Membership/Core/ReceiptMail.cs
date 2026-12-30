using System.Text.Json;
using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Membership.Core;

public sealed record ReceiptLine(string Label, int AmountKr);

public sealed record ReceiptPayload(int Season, IReadOnlyList<ReceiptLine> Lines, int TotalKr, bool Gym)
{
    // The labels hold names.
    public override string ToString() => nameof(ReceiptPayload);
}

/// <summary>
/// The receipt, and how to get into the clubhouse. The gym's code and booking calendar are read when
/// the mail is sent, not when it was queued: only members may have them, and they change.
/// </summary>
public sealed class ReceiptMail(IOptions<MembershipOptions> options) : IMailTemplate
{
    public const string TemplateName = "membership-receipt";

    public string Name => TemplateName;

    public static ReceiptPayload PayloadOf(Household household) =>
        new(household.Season, [.. household.Lines.Select(line => new ReceiptLine(line.Label, line.Amount.Kr))], household.Total.Kr, household.HasGym);

    public RenderedMail Render(string payload)
    {
        var receipt = JsonSerializer.Deserialize(payload, MembershipJson.Default.ReceiptPayload) ?? throw new JsonException("An empty payload");
        var subject = $"Kvitto: medlemskap i Floda Forsfarare {receipt.Season}";
        const string intro = "Välkommen till Floda Forsfarare! Här är det du har betalat för.";
        const string guideHeading = "Så kommer du in i klubbhuset";
        const string closing = "Har du frågor? Svara på det här mejlet.";
        (string Label, string Amount)[] lines = [.. receipt.Lines.Select(line => (line.Label, new Money(line.AmountKr).ToString()))];
        var total = new Money(receipt.TotalKr).ToString();
        string[] before =
        [
            "Klubbhuset öppnas med appen Parakey. Nyckeln kommer till e-postadressen som angavs för var och en i anmälan, och till din för den som är under 18 utan egen adress.",
            "Är du ny i Parakey:",
        ];
        string[] steps =
        [
            "Vänta på inbjudan från Parakey. Den kommer i ett eget mejl. Du kan inte skapa ett konto själv.",
            "Öppna inbjudan i telefonen och ladda ner appen via länken i den (gratis i App Store och Google Play). Då är du inloggad direkt.",
            "Vid dörren: öppna appen och tryck på låsets namn. Grönt betyder att dörren är öppen. Gult betyder att du ska gå närmare och försöka igen.",
        ];
        string[] after =
        [
            "Har du redan Parakey kommer ingen inbjudan: nyckeln dyker upp i appen.",
            $"Nyckeln gäller till och med 31 december {receipt.Season}.",
            .. receipt.Gym ? Gym() : [],
            "Kommer ingen inbjudan, eller syns ingen nyckel i appen? Svara på det här mejlet.",
        ];

        return new(subject,
            string.Join("\n\n",
            [
                intro,
                string.Join("\n", lines.Select(line => $"{line.Label}: {line.Amount}")),
                $"Summa: {total}",
                guideHeading,
                .. before,
                string.Join("\n", steps.Select((step, i) => $"{i + 1}. {step}")),
                .. after,
                closing,
            ]),
            ClubLayout.Page(subject, "Tack för din betalning!",
            [
                ClubLayout.Paragraph(intro),
                ClubLayout.Amounts(lines, total),
                ClubLayout.Heading(guideHeading),
                .. before.Select(ClubLayout.Paragraph),
                ClubLayout.Steps(steps),
                .. after.Select(ClubLayout.Paragraph),
                ClubLayout.Paragraph(closing),
            ]),
            ClubLayout.Logo);
    }

    private IEnumerable<string> Gym()
    {
        yield return options.Value.GymCode is { Length: > 0 } code
            ? $"Gymmet i klubbhuset har ett eget kodlås. Koden är {code}. Löpande information om gymmet kommer i gymmets Messenger-grupp."
            : "Gymmet i klubbhuset har ett eget kodlås. Koden och löpande information om gymmet kommer i gymmets Messenger-grupp.";
        if (options.Value.GymBookingUrl is { Length: > 0 } url)
            yield return $"Gympass på högst en och en halv timme bokas i gymmets bokningskalender: {url}";
    }
}
