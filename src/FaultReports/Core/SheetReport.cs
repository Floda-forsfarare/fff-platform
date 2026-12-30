namespace Fff.Platform.FaultReports.Core;

/// <summary>A row of the board's spreadsheet, without the reporter or the photos.</summary>
/// <param name="Reference">Empty in a row the board typed in itself.</param>
/// <param name="ReportedOn">Null when the board typed something else than a date.</param>
public sealed record SheetReport(string Reference, string What, string Description, DateOnly? ReportedOn, string Status, bool Listed)
{
    public const string New = "Ny";

    /// <summary>Open, and allowed on the page. The board may have typed the status in any case.</summary>
    public bool IsShown => Listed && !Is("Dold") && !Is("Åtgärdad");

    private bool Is(string status) => Status.Equals(status, StringComparison.OrdinalIgnoreCase);
}
