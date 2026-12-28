using Fff.Platform.Shared;

namespace Fff.Platform.FaultReports.Core;

/// <summary>What a visitor sent, checked. Only what needs doing is asked for.</summary>
public sealed record FaultReportForm
{
    public const int MaxPhotos = 3;
    public const long MaxPhotoBytes = 10 * 1024 * 1024;
    private const int MaxWhat = 120;
    private const int MaxDescription = 2000;
    private const int MaxName = 100;

    private FaultReportForm() { }

    public required string What { get; init; }
    public required string Description { get; init; }
    public required string? Name { get; init; }
    public required Email? Email { get; init; }
    public required bool Listed { get; init; }
    public required IReadOnlyList<Photo> Photos { get; init; }

    public static Result<FaultReportForm> Parse(string? what, string? description, string? name, string? email, string? listed, IEnumerable<Photo> photos)
    {
        what = what?.Trim() ?? "";
        description = (description?.Trim() ?? "").Replace("\r\n", "\n");
        name = name?.Trim() ?? "";
        var address = Email.Parse(email);
        List<Photo> sent = [.. photos.Where(photo => photo.Size > 0)];

        string?[] errors =
        [
            what.Length == 0 ? "Skriv vad som behöver åtgärdas."
                : what.Length > MaxWhat || !IsOneLine(what) ? $"Skriv vad som behöver åtgärdas på en rad, med högst {MaxWhat} tecken." : null,
            description.Length > MaxDescription || !IsText(description) ? $"Beskrivningen får vara högst {MaxDescription} tecken." : null,
            name.Length > MaxName || !IsOneLine(name) ? $"Namnet får vara högst {MaxName} tecken." : null,
            address is null && !string.IsNullOrWhiteSpace(email) ? "Kontrollera e-postadressen, eller lämna den tom." : null,
            sent.Count > MaxPhotos ? $"Bifoga högst {MaxPhotos} bilder." : null,
            sent.Any(photo => photo.Size > MaxPhotoBytes) ? $"En bild får vara högst {MaxPhotoBytes / 1024 / 1024} MB." : null,
        ];
        if (errors.OfType<string>().ToList() is { Count: > 0 } wrong)
            return new Failure(FailureKind.Invalid, "invalid_report", wrong);

        return new FaultReportForm
        {
            What = what,
            Description = description,
            Name = name.Length > 0 ? name : null,
            Email = address,
            // Only a "no" keeps it off the page.
            Listed = listed?.Trim() != "no",
            Photos = sent,
        };
    }

    public override string ToString() => nameof(FaultReportForm);

    private static bool IsOneLine(string text) => !text.Any(char.IsControl);

    private static bool IsText(string text) => !text.Any(c => char.IsControl(c) && c is not ('\n' or '\t' or '\r'));
}
