using System.ComponentModel.DataAnnotations;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Shared;

public sealed class GoogleOptions
{
    /// <summary>The service account; each spreadsheet is shared with it as an editor.</summary>
    [Required] public string ClientEmail { get; init; } = "";
    [Required] public string PrivateKey { get; init; } = "";
}

/// <summary>The board's spreadsheets.</summary>
public sealed class GoogleSheets(SheetsService service)
{
    // Shorter than the site waits for its answer.
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(8);

    public static GoogleSheets Connect(IOptions<GoogleOptions> options) => new(new SheetsService(new BaseClientService.Initializer
    {
        // A key pasted from Google's JSON file has its line breaks written as \n.
        HttpClientInitializer = new ServiceAccountCredential(new ServiceAccountCredential.Initializer(options.Value.ClientEmail)
        {
            Scopes = [SheetsService.Scope.Spreadsheets],
        }.FromPrivateKey(options.Value.PrivateKey.Replace("\\n", "\n"))),
        // An append is not repeatable: a retry after a lost answer would write the row twice.
        DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None,
    }));

    /// <summary>Written RAW: nothing a visitor typed can run as a formula.</summary>
    public async Task AppendAsync(string spreadsheetId, string tab, IReadOnlyList<IReadOnlyList<object>> rows, CancellationToken cancellationToken)
    {
        using var deadline = WithDeadline(cancellationToken);
        var request = service.Spreadsheets.Values.Append(
            new ValueRange { Values = [.. rows.Select(row => (IList<object>)[.. row])] }, spreadsheetId, Range(tab, "A1"));
        request.ValueInputOption = SpreadsheetsResource.ValuesResource.AppendRequest.ValueInputOptionEnum.RAW;
        request.InsertDataOption = SpreadsheetsResource.ValuesResource.AppendRequest.InsertDataOptionEnum.INSERTROWS;
        // The status decides: an answer cut short after it must not turn a written row into a failure,
        // and a second row at the next try.
        using var message = request.CreateRequest();
        using var response = await service.HttpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>The cells as shown, trimmed. Google leaves out empty cells at the end of a row.</summary>
    public async Task<IReadOnlyList<IReadOnlyList<string>>> ReadAsync(string spreadsheetId, string tab, string columns, CancellationToken cancellationToken)
    {
        using var deadline = WithDeadline(cancellationToken);
        var answer = await service.Spreadsheets.Values.Get(spreadsheetId, Range(tab, columns)).ExecuteAsync(deadline.Token);
        // Normalised: an "Å" typed as "A" and a ring is still an "Å".
        return [.. (answer.Values ?? []).Select(row => (IReadOnlyList<string>)[.. row.Select(cell => (cell?.ToString() ?? "").Normalize().Trim())])];
    }

    private static string Range(string tab, string cells) => $"'{tab.Replace("'", "''")}'!{cells}";

    private static CancellationTokenSource WithDeadline(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(Deadline);
        return source;
    }
}

public static class GoogleSheetsSetup
{
    /// <summary>Called by every slice that uses a spreadsheet; the first call counts.</summary>
    public static void AddGoogleSheets(this WebApplicationBuilder builder)
    {
        if (builder.Services.Any(service => service.ServiceType == typeof(GoogleSheets)))
            return;
        builder.AddValidatedOptions<GoogleOptions>("Google");
        builder.Services.AddSingleton(services => GoogleSheets.Connect(services.GetRequiredService<IOptions<GoogleOptions>>()));
    }
}
