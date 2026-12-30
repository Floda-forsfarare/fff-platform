using System.Collections.Concurrent;
using Fff.Platform.FaultReports.Core;

namespace Fff.Platform.FaultReports.Infrastructure;

/// <summary>The outside services in memory, for local runs and tests.</summary>
public sealed class FakeFaultReportServices : ICaptcha, IPhotoStore, IFaultReportSheet
{
    private readonly ConcurrentDictionary<string, (byte[] Content, string Type)> _photos = [];

    public bool CaptchaPasses { get; set; } = true;
    public bool SheetIsDown { get; set; }
    /// <summary>The spreadsheet's cells, which a test may edit as the board does.</summary>
    public List<IReadOnlyList<string>> Cells { get; } = [GoogleFaultReportSheet.Columns];
    public int PhotoCount => _photos.Count;

    public Task<bool> PassesAsync(string? token, string visitorAddress, CancellationToken cancellationToken) => Task.FromResult(CaptchaPasses);

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        _photos[key] = (copy.ToArray(), contentType);
    }

    public Task<StoredPhoto?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_photos.TryGetValue(key, out var photo) ? new StoredPhoto(new MemoryStream(photo.Content), photo.Type) : null);

    public Task AppendAsync(FaultReport report, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        lock (Cells)
            Cells.Add([.. GoogleFaultReportSheet.RowOf(report).Select(cell => cell.ToString()!)]);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SheetReport>> RowsAsync(CancellationToken cancellationToken)
    {
        ThrowIfDown();
        lock (Cells)
            return Task.FromResult(GoogleFaultReportSheet.Parse(Cells));
    }

    private void ThrowIfDown()
    {
        if (SheetIsDown)
            throw new HttpRequestException("The spreadsheet does not answer");
    }
}
