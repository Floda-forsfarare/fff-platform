using System.Security.Cryptography;
using System.Text;

namespace Fff.Platform.FaultReports.Core;

/// <summary>
/// A report as it was sent. The board's spreadsheet holds the status; this is the copy that stays if
/// a row there is changed or deleted.
/// </summary>
public sealed class FaultReport
{
    /// <summary>Short of a year, so the privacy policy's "at most a year" holds even if the job is late.</summary>
    public static readonly TimeSpan KeepReporter = TimeSpan.FromDays(360);

    private FaultReport() { }

    public Guid Id { get; private init; }
    public string Reference { get; private init; } = "";
    public string What { get; private init; } = "";
    public string Description { get; private init; } = "";
    public List<string> PhotoUrls { get; private init; } = [];
    public string? Name { get; private init; }
    public string? Email { get; private init; }
    /// <summary>Whether the site may list it: the reporter's choice.</summary>
    public bool Listed { get; private init; }
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset? InSheetAt { get; private set; }
    /// <summary>When a person was told that the spreadsheet still lacks it.</summary>
    public DateTimeOffset? AlertedAt { get; private set; }

    public static FaultReport New(FaultReportForm form, IEnumerable<string> photoUrls, DateTimeOffset now)
    {
        var id = Guid.NewGuid();
        return new()
        {
            Id = id,
            Reference = $"FEL-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToString())))[..8]}",
            What = form.What,
            Description = form.Description,
            PhotoUrls = [.. photoUrls],
            Name = form.Name,
            Email = form.Email?.Address,
            Listed = form.Listed,
            CreatedAt = now,
        };
    }

    public void WrittenToSheet(DateTimeOffset now) => InSheetAt = now;

    /// <summary>True once, when the spreadsheet has lacked the report for a day.</summary>
    public bool ShouldAlert(DateTimeOffset now)
    {
        if (AlertedAt is not null || now - CreatedAt <= TimeSpan.FromDays(1))
            return false;
        AlertedAt = now;
        return true;
    }
}
