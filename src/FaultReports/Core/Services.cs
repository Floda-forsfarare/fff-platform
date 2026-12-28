namespace Fff.Platform.FaultReports.Core;

/// <summary>The robot check. A token passes once, and a check that cannot be made is a no.</summary>
public interface ICaptcha
{
    Task<bool> PassesAsync(string? token, string visitorAddress, CancellationToken cancellationToken);
}

public sealed record StoredPhoto(Stream Content, string ContentType);

/// <summary>The reports' photos, for the board, each under a key nobody can guess.</summary>
public interface IPhotoStore
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    Task<StoredPhoto?> GetAsync(string key, CancellationToken cancellationToken);
}

/// <summary>The board's spreadsheet, where the status is set and the board may add rows of its own.</summary>
public interface IFaultReportSheet
{
    Task AppendAsync(FaultReport report, CancellationToken cancellationToken);

    /// <summary>In the spreadsheet's order, oldest first.</summary>
    Task<IReadOnlyList<SheetReport>> RowsAsync(CancellationToken cancellationToken);
}
