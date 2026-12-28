using System.Globalization;
using Fff.Platform.FaultReports.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.FaultReports.Infrastructure;

/// <summary>
/// One for the whole application, since it keeps the rows for a minute: the page asks on every visit.
/// </summary>
public sealed class GoogleFaultReportSheet(GoogleSheets sheets, IOptions<FaultReportServiceOptions> options, TimeProvider time) : IFaultReportSheet
{
    /// <summary>The header row. Columns after these are the board's own.</summary>
    public static readonly string[] Columns = ["Anmäld", "Referens", "Vad", "Beskrivning", "Bilder", "Namn", "E-post", "Status", "Åtgärdad den", "Visas på sidan"];
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);

    private sealed record Cached(DateTimeOffset At, IReadOnlyList<SheetReport> Rows);

    private Cached? _cached;
    private int _appends;

    public async Task AppendAsync(FaultReport report, CancellationToken cancellationToken)
    {
        try
        {
            await sheets.AppendAsync(options.Value.SpreadsheetId, options.Value.Tab, [RowOf(report)], cancellationToken);
        }
        finally
        {
            // Also after a failure: the row may have been written before the answer was lost.
            Interlocked.Increment(ref _appends);
            _cached = null;
        }
    }

    public async Task<IReadOnlyList<SheetReport>> RowsAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_cached is { } cached && now - cached.At < Keep)
            return cached.Rows;

        var appends = Volatile.Read(ref _appends);
        var rows = Parse(await sheets.ReadAsync(options.Value.SpreadsheetId, options.Value.Tab, "A1:J", cancellationToken));
        // A read that an append overlapped may lack its row, so it is not kept.
        if (appends == Volatile.Read(ref _appends))
            _cached = new(now, rows);
        return rows;
    }

    public static IReadOnlyList<object> RowOf(FaultReport r) =>
    [
        SwedishTime.Local(r.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        r.Reference, r.What, r.Description, string.Join("\n", r.PhotoUrls), r.Name ?? "", r.Email ?? "", SheetReport.New, "", r.Listed ? "Ja" : "Nej",
    ];

    public static IReadOnlyList<SheetReport> Parse(IReadOnlyList<IReadOnlyList<string>> cells)
    {
        // Columns are read by place: a header that moved means the columns did too.
        if (cells.Count == 0 || !cells[0].Take(Columns.Length).SequenceEqual(Columns))
            throw new InvalidOperationException("The fault report spreadsheet's header row is not the expected one");

        return [.. from row in cells.Skip(1)
                   let cell = (Func<int, string>)(i => row.ElementAtOrDefault(i) ?? "")
                   // What needs doing is what makes a row a report.
                   where cell(2).Length > 0
                   select new SheetReport(cell(1), cell(2), cell(3), DayOf(cell(0)),
                       cell(7) is { Length: > 0 } status ? status : SheetReport.New,
                       !cell(9).Equals("nej", StringComparison.OrdinalIgnoreCase))];
    }

    private static DateOnly? DayOf(string text) =>
        text.Length >= 10 && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
