using System.Net;
using System.Text.Json;
using Fff.Platform.Mail.Core;

namespace Fff.Platform.FaultReports.Core;

public sealed record FaultReportMailPayload(string Reference, string What, string Description, IReadOnlyList<string> PhotoUrls, string? Name, string? Email, bool Listed)
{
    public override string ToString() => $"{nameof(FaultReportMailPayload)} {Reference}";
}

/// <summary>A new report, to the board. Plain: it is the club's own mail.</summary>
public sealed class FaultReportMail : IMailTemplate
{
    public const string TemplateName = "fault-report";

    public string Name => TemplateName;

    public static FaultReportMailPayload PayloadOf(FaultReport r) => new(r.Reference, r.What, r.Description, r.PhotoUrls, r.Name, r.Email, r.Listed);

    public RenderedMail Render(string payload)
    {
        var report = JsonSerializer.Deserialize(payload, FaultReportsJson.Default.FaultReportMailPayload) ?? throw new JsonException("An empty payload");
        var reporter = report.Name is null && report.Email is null
            ? "Anmälaren lämnade inget namn eller e-post."
            : $"Anmäld av: {string.Join(", ", new[] { report.Name, report.Email }.OfType<string>())}";
        var onPage = report.Listed
            ? "Status \"Åtgärdad\" eller \"Dold\" tar bort anmälan från sidan med felanmälningar."
            : "Anmälaren har valt att anmälan inte ska visas på sidan med felanmälningar: kolumnen \"Visas på sidan\" står på \"Nej\".";
        string[] paragraphs =
        [
            $"En ny felanmälan i klubbhuset, {report.Reference}.",
            $"Vad: {report.What}",
            $"Beskrivning: {(report.Description.Length > 0 ? report.Description : "ingen")}",
            report.PhotoUrls.Count > 0 ? $"Bilder:\n{string.Join("\n", report.PhotoUrls)}" : "Inga bilder.",
            reporter,
            $"Sätt status i kalkylarket Felanmälan, fliken Felanmälningar. {onPage}",
        ];
        var subject = $"Felanmälan: {report.What}";
        var body = string.Concat(paragraphs.Select(p => $"<p>{WebUtility.HtmlEncode(p).Replace("\n", "<br>")}</p>"));
        foreach (var url in report.PhotoUrls.Select(WebUtility.HtmlEncode))
            body = body.Replace($"<br>{url}", $"<br><a href=\"{url}\">{url}</a>");
        return new(subject, string.Join("\n\n", paragraphs),
            $"<!doctype html><html lang=\"sv\"><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(subject)}</title></head>" +
            $"<body style=\"font-family:Arial,Helvetica,sans-serif;font-size:15px;line-height:1.55;\">{body}</body></html>");
    }
}
