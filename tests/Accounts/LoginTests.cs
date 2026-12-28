using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fff.Platform.Tests.Accounts;

public sealed partial class LoginTests(PlatformFixture platform)
{
    private const string Board = "board@example.com";
    private const string Nils = "nils@example.com";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<TestApp> AppAsync() => platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", $"other@example.com, {Board}"));

    /// <summary>A browser: it keeps the session cookie, which is only sent over https.</summary>
    private static HttpClient Browser(TestApp app) => app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://api.example") });

    private static Task<HttpResponseMessage> AskForCodeAsync(HttpClient browser, string email) => browser.PostAsJsonAsync("/api/login/code", new { email }, Cancel);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient browser, string email, string code) => browser.PostAsJsonAsync("/api/login", new { email, code }, Cancel);

    private static string LastCode(TestApp app) => Code().Match(app.Service<FakeMailer>().Mails.Last().Mail.Text).Value;

    [GeneratedRegex("[0-9]{6}")]
    private static partial Regex Code();

    private static string AnotherThan(string code) => code == "000000" ? "000001" : "000000";

    private static async Task<HttpClient> SignedInAsync(TestApp app, string email)
    {
        var browser = Browser(app);
        Assert.Equal(HttpStatusCode.NoContent, (await AskForCodeAsync(browser, email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(browser, email, LastCode(app))).StatusCode);
        return browser;
    }

    private static async Task<HttpStatusCode> MeStatusAsync(HttpClient browser) => (await browser.GetAsync("/api/me", Cancel)).StatusCode;

    /// <summary>A paid family for 2027: Nils who signed up, Maja with an address of her own and Olle without.</summary>
    private static async Task AddFamilyAsync(TestApp app, bool paid = true)
    {
        var now = app.Clock.Now;
        var signup = new Signup(PriceList.Club.Plan("familj")!, [Member("Nils", "Nils@Example.com"), Member("Maja", "maja@example.com"), Member("Olle", null)]);
        var household = Household.New(signup, PriceList.Club, new(2027), app.Service<PersonnummerSealer>(), now);
        if (paid)
            household.Paid(now);
        await app.InDbAsync(async db =>
        {
            db.Add(household);
            return await db.SaveChangesAsync(Cancel);
        });

        static NewMember Member(string name, string? email) =>
            new(name, "Svensson", Personnummer.Parse("19850314-2393")!, email is null ? null : Email.Parse(email), null, false, false, [], null, null);
    }

    [Fact]
    public async Task A_member_signs_in_with_a_mailed_code_and_acts_for_children_without_an_address()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, " NILS@example.com");
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        Assert.Equal((Nils, "member"), (me.GetProperty("email").GetString(), me.GetProperty("role").GetString()));
        Assert.Equal(["Nils", "Olle"], me.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("firstName").GetString()));

        using var maja = await SignedInAsync(app, "maja@example.com");
        var hers = await maja.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        Assert.Equal("Maja", Assert.Single(hers.GetProperty("people").EnumerateArray()).GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task The_answer_does_not_tell_who_is_a_member()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app, paid: false);
        using var browser = Browser(app);
        var (board, stranger, unpaid) = (await AskForCodeAsync(browser, Board), await AskForCodeAsync(browser, "stranger@example.com"), await AskForCodeAsync(browser, Nils));
        Assert.All([board, stranger, unpaid], response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Equal(Board, Assert.Single(app.Service<FakeMailer>().Mails).To);

        var wrong = await (await LoginAsync(browser, Board, AnotherThan(LastCode(app)))).Content.ReadAsStringAsync(Cancel);
        Assert.Equal(wrong, await (await LoginAsync(browser, "stranger@example.com", "123456")).Content.ReadAsStringAsync(Cancel));
        Assert.Contains("wrong_code", wrong);
    }

    [Fact]
    public async Task A_request_for_a_code_takes_the_same_time_for_any_address()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:LoginAnswerTime", "00:00:01"));
        var started = System.Diagnostics.Stopwatch.StartNew();
        await AskForCodeAsync(Browser(app), "stranger@example.com");
        Assert.True(started.Elapsed > TimeSpan.FromSeconds(0.9));
    }

    [Fact]
    public async Task A_slow_mail_provider_does_not_slow_the_answer()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", Board)
            .UseSetting("Accounts:LoginAnswerTime", "00:00:01")
            .ConfigureTestServices(services => services.AddSingleton<IMailer, SlowMailer>()));
        using var browser = Browser(app);
        // The first request of an application is slow by itself.
        await AskForCodeAsync(browser, "stranger@example.com");
        var started = System.Diagnostics.Stopwatch.StartNew();
        await AskForCodeAsync(browser, Board);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3));
    }

    private sealed class SlowMailer : IMailer
    {
        public async Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new Sent();
        }
    }

    [Fact]
    public async Task A_code_that_was_replaced_or_has_expired_is_not_mailed()
    {
        await using var app = await AppAsync();
        using var browser = Browser(app);
        var mailer = app.Service<FakeMailer>();
        mailer.Outcome = new TryLater("busy");
        await AskForCodeAsync(browser, Board);
        app.Clock.Now += TimeSpan.FromMinutes(1);
        mailer.Outcome = new Sent();
        await AskForCodeAsync(browser, Board);
        Assert.Single(mailer.Mails);

        mailer.Outcome = new TryLater("busy");
        await AskForCodeAsync(browser, Board);
        app.Clock.Now += LoginCode.Lifetime;
        mailer.Outcome = new Sent();
        await app.RunHourlyJobsAsync();
        Assert.Single(mailer.Mails);
    }

    [Fact]
    public async Task A_code_works_once_and_for_ten_minutes()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var used = LastCode(app);
        using var second = Browser(app);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(second, Board, used)).StatusCode);

        await AskForCodeAsync(second, Board);
        app.Clock.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(second, Board, LastCode(app))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(second));
    }

    [Fact]
    public async Task Many_logins_at_once_with_one_code_sign_in_once()
    {
        await using var app = await AppAsync();
        await AskForCodeAsync(Browser(app), Board);
        var code = LastCode(app);
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => LoginAsync(Browser(app), Board, code)));
        Assert.Single(answers, answer => answer.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_code_takes_five_guesses_and_an_address_five_codes_an_hour()
    {
        await using var app = await AppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var codes = scope.ServiceProvider.GetRequiredService<LoginCodes>();
        var protector = app.Service<CodeProtector>();

        var code = protector.Unprotect((await codes.NewAsync(Board, Cancel))!)!;
        for (var i = 0; i < 5; i++)
            Assert.False(await codes.UseAsync(Board, AnotherThan(code), Cancel));
        Assert.False(await codes.UseAsync(Board, code, Cancel));

        for (var i = 0; i < 4; i++)
            Assert.NotNull(await codes.NewAsync(Board, Cancel));
        Assert.Null(await codes.NewAsync(Board, Cancel));
        app.Clock.Now += TimeSpan.FromHours(1);
        var next = protector.Unprotect((await codes.NewAsync(Board, Cancel))!)!;
        Assert.True(await codes.UseAsync(Board, next, Cancel));
    }

    [Fact]
    public async Task The_code_is_nowhere_in_the_database_in_the_clear()
    {
        await using var app = await AppAsync();
        await AskForCodeAsync(Browser(app), Board);
        var code = LastCode(app);
        Assert.DoesNotContain(code, (await app.InDbAsync(db => db.Set<OutboxMail>().SingleAsync(Cancel))).Payload);
        Assert.DoesNotContain(code, (await app.InDbAsync(db => db.Set<LoginCode>().SingleAsync(Cancel))).ProtectedCode);
    }

    [Fact]
    public async Task The_session_cookie_is_out_of_reach_for_scripts_and_other_sites()
    {
        await using var app = await AppAsync();
        using var browser = Browser(app);
        await AskForCodeAsync(browser, Board);
        var cookie = Assert.Single((await LoginAsync(browser, Board, LastCode(app))).Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("__Host-session=", cookie);
        Assert.All(["secure", "httponly", "samesite=lax", "path=/"], part => Assert.Contains(part, cookie));
        Assert.DoesNotContain("domain=", cookie);
    }

    [Fact]
    public async Task Without_a_session_the_answer_is_401_in_the_usual_shape()
    {
        await using var app = await AppAsync();
        var response = await Browser(app).GetAsync("/api/me", Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("not_signed_in", (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Code);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(browser));
        await browser.PostAsync("/api/logout", null, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task The_board_is_signed_in_for_twelve_hours_and_a_member_for_ninety_days()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var board = await SignedInAsync(app, Board);
        using var member = await SignedInAsync(app, Nils);
        app.Clock.Now += TimeSpan.FromHours(11.9);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(board));
        app.Clock.Now += TimeSpan.FromHours(0.2);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(board));
        app.Clock.Now += TimeSpan.FromDays(89);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(member));
        app.Clock.Now += TimeSpan.FromDays(1);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(member));
    }

    [Fact]
    public async Task Losing_the_membership_ends_a_session_that_is_open()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        app.Clock.Now = new(2027, 12, 30, 12, 0, 0, TimeSpan.Zero);
        using var browser = await SignedInAsync(app, Nils);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(browser));
        app.Clock.Now = new(2028, 1, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task Signing_in_again_uses_the_same_account_and_one_not_used_for_a_year_is_deleted()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        using var second = await SignedInAsync(app, Board);
        Assert.Equal(1, await app.InDbAsync(db => db.Set<Account>().CountAsync(Cancel)));

        app.Clock.Now += TimeSpan.FromDays(364);
        await app.RunHourlyJobsAsync();
        Assert.Equal((1, 0), (await app.InDbAsync(db => db.Set<Account>().CountAsync(Cancel)), await app.InDbAsync(db => db.Set<LoginCode>().CountAsync(Cancel))));
        app.Clock.Now += TimeSpan.FromDays(2);
        await app.RunHourlyJobsAsync();
        Assert.Equal(0, await app.InDbAsync(db => db.Set<Account>().CountAsync(Cancel)));
    }

    [Fact]
    public async Task The_site_may_send_the_cookie_and_other_sites_may_not()
    {
        await using var app = await AppAsync();
        Assert.Equal((TestApp.Site, "true"), await AskAsync(TestApp.Site));
        Assert.Equal((null, null), await AskAsync("https://evil.example"));

        async Task<(string?, string?)> AskAsync(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me") { Headers = { { "Origin", origin } } };
            var headers = (await Browser(app).SendAsync(request, Cancel)).Headers;
            return (Header("Access-Control-Allow-Origin"), Header("Access-Control-Allow-Credentials"));
            string? Header(string name) => headers.TryGetValues(name, out var values) ? values.Single() : null;
        }
    }

    [Fact]
    public async Task The_keys_that_sign_sessions_are_encrypted_with_the_certificate()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        using var certificate = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=test", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
        var pfx = Convert.ToBase64String(certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx));
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:KeyCertificate", pfx));

        // Also one that has expired: nobody but us needs to trust it.
        var protector = app.Service<CodeProtector>();
        Assert.Equal("123456", protector.Unprotect(protector.Protect("123456")));
        var xml = (await app.InDbAsync(db => db.Set<DataProtectionKey>().SingleAsync(Cancel))).Xml!;
        Assert.Contains("EncryptedData", xml);
        Assert.DoesNotContain("<value>", xml);
    }
}
