using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fff.Platform.FaultReports;
using Fff.Platform.FaultReports.Core;
using Fff.Platform.FaultReports.Infrastructure;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Shared;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Tests.FaultReports;

public sealed class FaultReportTests(PlatformFixture platform)
{
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static MultipartFormDataContent Form(string what = "Lampan i gymmet är trasig", string? email = null, string? name = null, string listed = "yes", string description = "", params byte[][] photos)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(what), "what" }, { new StringContent(description), "description" }, { new StringContent(name ?? ""), "name" },
            { new StringContent(email ?? ""), "email" }, { new StringContent(listed), "listed" }, { new StringContent("token"), "cf-turnstile-response" },
        };
        foreach (var photo in photos)
            form.Add(new ByteArrayContent(photo), "photos", "photo.jpg");
        return form;
    }

    private static Task<HttpResponseMessage> SendAsync(TestApp app, MultipartFormDataContent form) => app.CreateClient().PostAsync("/api/reports", form, Cancel);

    private static Task<List<FaultReport>> StoredAsync(TestApp app) => app.InDbAsync(db => db.Set<FaultReport>().ToListAsync(Cancel));

    private static async Task<JsonElement> ListAsync(TestApp app) =>
        (await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/reports", Cancel)).GetProperty("reports");

    [Fact]
    public async Task A_report_is_kept_mailed_to_the_board_and_written_to_the_spreadsheet()
    {
        await using var app = await platform.AppAsync();
        var response = await SendAsync(app, Form(name: "Nils", email: "nils@example.com", description: "Rad <b>ett</b>\r\nRad två", photos: [Jpeg, Jpeg]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var report = Assert.Single(await StoredAsync(app));
        Assert.Matches("^FEL-[0-9A-F]{8}$", report.Reference);
        Assert.Equal(report.Reference, (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("reference").GetString());
        Assert.NotNull(report.InSheetAt);
        Assert.Equal(["2026-12-28 11:00", report.Reference, "Lampan i gymmet är trasig", "Rad <b>ett</b>\nRad två", string.Join("\n", report.PhotoUrls), "Nils", "nils@example.com", "Ny", "", "Ja"],
            app.Service<FakeFaultReportServices>().Cells[1]);

        var (to, mail, _) = Assert.Single(app.Service<FakeMailer>().Mails);
        Assert.Equal("info@flodaforsfarare.se", to);
        Assert.Equal("Felanmälan: Lampan i gymmet är trasig", mail.Subject);
        Assert.Contains("Anmäld av: Nils, nils@example.com", mail.Text);
        Assert.Contains("Rad &lt;b&gt;ett&lt;/b&gt;<br>Rad tv", mail.Html);
        Assert.All(report.PhotoUrls, url => Assert.Contains($"<a href=\"{url}\">", mail.Html));
    }

    [Fact]
    public async Task A_photo_is_served_from_its_own_address_only()
    {
        await using var app = await platform.AppAsync();
        await SendAsync(app, Form(photos: Jpeg));
        var url = new Uri(Assert.Single(Assert.Single(await StoredAsync(app)).PhotoUrls));

        var photo = await app.CreateClient().GetAsync(url.AbsolutePath, Cancel);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", photo.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Jpeg, await photo.Content.ReadAsByteArrayAsync(Cancel));
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/api/reports/photos/{Guid.NewGuid()}", Cancel)).StatusCode);
    }

    [Fact]
    public async Task What_the_form_cannot_take_is_told_and_nothing_is_kept()
    {
        await using var app = await platform.AppAsync();
        var response = await SendAsync(app, Form(what: " ", email: "not-an-address", photos: [Jpeg, Jpeg, Jpeg, Jpeg]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel);
        Assert.Equal("invalid_report", error!.Code);
        Assert.Equal(["Skriv vad som behöver åtgärdas.", "Kontrollera e-postadressen, eller lämna den tom.", "Bifoga högst 3 bilder."], error.Errors);
        Assert.Empty(await StoredAsync(app));
    }

    [Fact]
    public async Task A_file_that_is_no_photo_and_a_failed_robot_check_are_refused()
    {
        await using var app = await platform.AppAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(app, Form(photos: "<svg onload=alert(1)>"u8.ToArray()))).StatusCode);
        app.Service<FakeFaultReportServices>().CaptchaPasses = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(app, Form(photos: Jpeg))).StatusCode);
        Assert.Empty(await StoredAsync(app));
        Assert.Equal(0, app.Service<FakeFaultReportServices>().PhotoCount);
    }

    [Fact]
    public async Task The_eleventh_report_in_a_minute_is_refused()
    {
        await using var app = await platform.AppAsync();
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(app, Form())).StatusCode);
        var response = await SendAsync(app, Form());
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("too_many_attempts", (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Code);
    }

    [Fact]
    public async Task A_spreadsheet_that_is_down_costs_nothing_and_gets_the_row_later()
    {
        await using var app = await platform.AppAsync();
        var services = app.Service<FakeFaultReportServices>();
        services.SheetIsDown = true;
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(app, Form())).StatusCode);
        Assert.Single(app.Service<FakeMailer>().Mails);

        app.Clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(HttpStatusCode.OK, (await app.RunHourlyJobsAsync()).StatusCode);
        Assert.Null(Assert.Single(await StoredAsync(app)).AlertedAt);
        app.Clock.Now += TimeSpan.FromDays(1);
        await app.RunHourlyJobsAsync();
        var alerted = Assert.Single(await StoredAsync(app)).AlertedAt;
        Assert.NotNull(alerted);

        services.SheetIsDown = false;
        app.Clock.Now += TimeSpan.FromHours(1);
        await app.RunHourlyJobsAsync();
        await app.RunHourlyJobsAsync();
        Assert.Equal(2, services.Cells.Count);
        Assert.Equal(alerted, Assert.Single(await StoredAsync(app)).AlertedAt);
    }

    [Fact]
    public async Task A_reporter_is_forgotten_after_360_days_and_the_report_stays()
    {
        await using var app = await platform.AppAsync();
        await SendAsync(app, Form(name: "Nils", email: "nils@example.com"));
        app.Clock.Now += TimeSpan.FromDays(359);
        await app.RunHourlyJobsAsync();
        Assert.Equal("Nils", Assert.Single(await StoredAsync(app)).Name);
        app.Clock.Now += TimeSpan.FromDays(2);
        await app.RunHourlyJobsAsync();
        var report = Assert.Single(await StoredAsync(app));
        Assert.Equal((null, null, "Lampan i gymmet är trasig"), (report.Name, report.Email, report.What));
    }

    [Fact]
    public async Task The_page_lists_open_reports_newest_first_without_the_reporter()
    {
        await using var app = await platform.AppAsync();
        var cells = app.Service<FakeFaultReportServices>().Cells;
        cells.Add(["i höstas", "", "Styrelsens egen rad"]);
        cells.Add(["2026-12-01 10:00", "FEL-1", "Lagad", "", "", "", "", "åtgärdad"]);
        cells.Add(["2026-12-01 10:00", "FEL-2", "Dold", "", "", "", "", "Dold"]);
        await SendAsync(app, Form(what: "Hemlig", listed: "no"));
        await SendAsync(app, Form(what: "Ny lampa", name: "Nils", email: "nils@example.com", photos: Jpeg));

        var reports = await ListAsync(app);
        Assert.Equal(["Ny lampa", "Styrelsens egen rad"], reports.EnumerateArray().Select(r => r.GetProperty("what").GetString()));
        Assert.Equal(["2026-12-28", null], reports.EnumerateArray().Select(r => r.GetProperty("reportedOn").GetString()));
        Assert.DoesNotContain("nils", reports.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("photos", reports.GetRawText());
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_or_whose_columns_moved_is_a_502()
    {
        await using var app = await platform.AppAsync();
        app.Service<FakeFaultReportServices>().Cells[0] = ["Referens", "Anmäld"];
        Assert.Equal(HttpStatusCode.BadGateway, (await app.CreateClient().GetAsync("/api/reports", Cancel)).StatusCode);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_mail_that_could_not_go_with_the_report_goes_later(bool paused, int attempts)
    {
        await using var app = await platform.AppAsync();
        var mailer = app.Service<FakeMailer>();
        mailer.Outcome = paused ? new Paused(app.Clock.Now.AddMinutes(5), "quota", NeedsPerson: false) : new TryLater("no answer");
        await SendAsync(app, Form());
        var mail = await app.InDbAsync(db => db.Set<OutboxMail>().SingleAsync(Cancel));
        Assert.Equal((MailStatus.Pending, attempts), (mail.Status, mail.Attempts));

        mailer.Outcome = new Sent();
        app.Clock.Now += TimeSpan.FromMinutes(5);
        await app.RunHourlyJobsAsync();
        Assert.Single(mailer.Mails);
    }

    [Fact]
    public async Task A_form_that_cannot_be_read_says_so()
    {
        await using var app = await platform.AppAsync();
        var broken = new StringContent("no parts here");
        broken.Headers.ContentType = new("multipart/form-data") { Parameters = { new("boundary", "x") } };
        var response = await app.CreateClient().PostAsync("/api/reports", broken, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unreadable", (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Code);
    }

    [Fact]
    public async Task A_row_Google_took_is_written_even_when_its_answer_is_cut_short()
    {
        using var service = new SheetsService(new BaseClientService.Initializer
        {
            HttpClientFactory = new StubClientFactory(_ => Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new BrokenStream()) })),
        });
        await new GoogleSheets(service).AppendAsync("sheet", "tab", [["cell"]], Cancel);
    }

    [Theory]
    [InlineData("info@localhost")]
    [InlineData(null)]
    public async Task An_address_for_reports_that_cannot_be_mailed_stops_the_start(string? address)
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("FaultReports:NotifyEmail", address ?? $"{new string('a', 250)}@example.com"));
        Assert.Contains("NotifyEmail", Assert.ThrowsAny<Exception>(() => app.CreateClient()).ToString());
    }

    [Theory]
    [InlineData(TestApp.Site, true)]
    [InlineData("https://other.example", false)]
    public async Task Only_the_clubs_site_may_read_answers_in_a_browser(string origin, bool allowed)
    {
        await using var app = await platform.AppAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/reports") { Headers = { { "Origin", origin } } };
        var response = await app.CreateClient().SendAsync(request, Cancel);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Google_gets_the_row_raw_once_even_when_it_fails()
    {
        List<HttpRequestMessage> requests = [];
        using var service = new SheetsService(new BaseClientService.Initializer
        {
            HttpClientFactory = new StubClientFactory(request =>
            {
                requests.Add(request);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") });
            }),
            DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None,
        });
        await Assert.ThrowsAnyAsync<Exception>(() => new GoogleSheets(service).AppendAsync("sheet", "Fel's", [["=1+1"]], Cancel));
        var url = Uri.UnescapeDataString(Assert.Single(requests).RequestUri!.ToString());
        Assert.Contains("'Fel''s'!A1:append", url);
        Assert.Contains("valueInputOption=RAW", url);
        Assert.Contains("insertDataOption=INSERT_ROWS", url);
    }

    [Theory]
    [InlineData("""{"success":true}""", true)]
    [InlineData("""{"success":false}""", false)]
    [InlineData("<html>", false)]
    public async Task Turnstile_must_say_yes(string answer, bool passes)
    {
        using var http = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage { Content = new StringContent(answer, null, "application/json") })));
        var captcha = new Turnstile(http, Options.Create(new FaultReportServiceOptions { TurnstileSecret = "secret" }), NullLogger<Turnstile>.Instance);
        Assert.Equal(passes, await captcha.PassesAsync("token", "192.0.2.1", Cancel));
        Assert.False(await captcha.PassesAsync("", "192.0.2.1", Cancel));
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("cut short");
    }

    private sealed class StubClientFactory(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : Google.Apis.Http.HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => new StubHandler(answer);
    }
}
