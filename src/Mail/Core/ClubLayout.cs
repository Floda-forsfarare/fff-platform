using System.Net;
using System.Text.RegularExpressions;

namespace Fff.Platform.Mail.Core;

/// <summary>
/// A mail to members in the site's colours. Tables and inline styles only, which mail programs show
/// closely alike. The logo is inside the mail, so it shows without remote images.
/// </summary>
public static partial class ClubLayout
{
    private const string Paper = "#f5ebda";
    private const string Card = "#fcf8f0";
    private const string Rule = "#ede1cc";
    private const string Ink = "#1f3347";
    private const string SoftInk = "#4d5f70";
    private const string Blue = "#2b5c8f";
    private const string Serif = "Georgia, 'Palatino Linotype', Palatino, 'Book Antiqua', serif";
    private const string ClubMail = "info@flodaforsfarare.se";

    public static InlineImage Logo { get; } = new("logo", "floda-forsfarare.png", "image/png", LoadLogo());

    /// <summary>The body is HTML from the methods below, which escape what they are given.</summary>
    public static string Page(string title, string heading, params IEnumerable<string> body) =>
        $"""
        <!doctype html><html lang="sv"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="color-scheme" content="light only"><title>{Escape(title)}</title></head>
        <body style="margin:0;padding:0;background:{Paper};">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Paper};"><tr><td align="center" style="padding:28px 12px;">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:{Card};border-radius:6px;font-family:{Serif};color:{Ink};">
        <tr><td style="padding:28px 28px 4px;"><table role="presentation" cellpadding="0" cellspacing="0"><tr>
        <td style="vertical-align:middle;"><img src="cid:{Logo.ContentId}" width="64" height="64" alt="" style="display:block;border:0;"></td>
        <td style="vertical-align:middle;padding-left:14px;font-size:20px;color:{Blue};">Floda Forsfarare</td>
        </tr></table></td></tr>
        <tr><td style="padding:20px 28px 28px;">
        <h1 style="margin:0 0 10px;font-weight:normal;font-size:26px;line-height:1.2;color:{Blue};">{Escape(heading)}</h1>
        {string.Join("\n", body)}
        </td></tr>
        <tr><td style="padding:16px 28px 24px;border-top:1px solid {Rule};font-size:13px;line-height:1.5;color:{SoftInk};">Floda Forsfarare &middot; Lissforsvägen 16, 786 95 Dala-Floda &middot; <a href="mailto:{ClubMail}" style="color:{Blue};">{ClubMail}</a></td></tr>
        </table></td></tr></table></body></html>
        """;

    /// <summary>A web address in the text becomes a link.</summary>
    public static string Paragraph(string text) =>
        $"""<p style="margin:0 0 12px;font-size:15px;line-height:1.55;">{WebAddress().Replace(Escape(text), $"""<a href="$0" style="color:{Blue};">$0</a>""")}</p>""";

    public static string Heading(string text) =>
        $"""<h2 style="margin:28px 0 10px;font-weight:normal;font-size:20px;line-height:1.25;color:{Blue};">{Escape(text)}</h2>""";

    public static string Steps(IEnumerable<string> steps) =>
        $"""<ol style="margin:0 0 12px;padding-left:22px;font-size:15px;line-height:1.55;">{string.Concat(steps.Select(step => $"""<li style="margin:0 0 6px;">{Escape(step)}</li>"""))}</ol>""";

    /// <summary>What was bought, a line each, and the sum last.</summary>
    public static string Amounts(IEnumerable<(string Label, string Amount)> lines, string total)
    {
        const string cell = $"padding:7px 0;border-bottom:1px solid {Rule};";
        var rows = string.Concat(lines.Select(line =>
            $"""<tr><td style="{cell}">{Escape(line.Label)}</td><td align="right" style="{cell}padding-left:16px;white-space:nowrap;">{Escape(line.Amount)}</td></tr>"""));
        return $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:0 0 22px;border-collapse:collapse;font-size:15px;line-height:1.45;color:{Ink};">{rows}<tr><td style="padding:12px 0 0;font-weight:bold;">Summa</td><td align="right" style="padding:12px 0 0 16px;font-weight:bold;white-space:nowrap;">{Escape(total)}</td></tr></table>""";
    }

    private static string Escape(string text) => WebUtility.HtmlEncode(text);

    [GeneratedRegex(@"https://[^\s<]+")]
    private static partial Regex WebAddress();

    private static byte[] LoadLogo()
    {
        using var stream = typeof(ClubLayout).Assembly.GetManifestResourceStream("logo.png")!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
