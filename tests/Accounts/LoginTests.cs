using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Tests.Accounts;

public sealed partial class LoginTests(PlatformFixture platform)
{
    internal const string Board = "board@example.com";
    internal const string Nils = "nils@example.com";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<TestApp> AppAsync() => platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", $"other@example.com, {Board}"));

    /// <summary>A browser: it keeps cookies, and does not follow redirects, so that a test can see them.</summary>
    internal static HttpClient Browser(TestApp app) => app.CreateDefaultClient(new Uri("https://api.example"), new CookieJar());

    internal static Task<HttpResponseMessage> AskForCodeAsync(HttpClient browser, string email) => browser.PostAsJsonAsync("/api/login/code", new { email }, Cancel);

    internal static Task<HttpResponseMessage> LoginAsync(HttpClient browser, string email, string code) => browser.PostAsJsonAsync("/api/login", new { email, code }, Cancel);

    internal static string LastCode(TestApp app) => Code().Match(app.Service<FakeMailer>().Mails.Last().Mail.Text).Value;

    [GeneratedRegex("[0-9]{6}")]
    private static partial Regex Code();

    internal static string AnotherThan(string code) => code == "000000" ? "000001" : "000000";

    internal static async Task<HttpClient> SignedInAsync(TestApp app, string email)
    {
        var browser = Browser(app);
        Assert.Equal(HttpStatusCode.NoContent, (await AskForCodeAsync(browser, email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(browser, email, LastCode(app))).StatusCode);
        return browser;
    }

    internal static async Task<HttpStatusCode> MeStatusAsync(HttpClient browser) => (await browser.GetAsync("/api/me", Cancel)).StatusCode;

    /// <summary>A paid family for 2027: Nils who signed up, Maja with an address of her own and Olle without.</summary>
    internal static async Task AddFamilyAsync(TestApp app, bool paid = true, int season = 2027, string lastName = "Svensson")
    {
        var now = app.Clock.Now;
        var signup = new Signup(PriceList.Club.Plan("familj")!, [Member("Nils", "Nils@Example.com"), Member("Maja", "maja@example.com"), Member("Olle", null)]);
        var household = Household.New(signup, PriceList.Club, new(season), app.Service<PersonnummerSealer>(), now);
        if (paid)
            household.Paid(now);
        await app.InDbAsync(async db =>
        {
            db.Add(household);
            return await db.SaveChangesAsync(Cancel);
        });

        NewMember Member(string name, string? email) =>
            new(name, lastName, Personnummer.Parse("19850314-2393")!, email is null ? null : Email.Parse(email), null, false, false, [], null, null);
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
    public async Task A_slow_mail_provider_does_not_slow_the_answer_and_a_shutdown_waits_for_the_mail()
    {
        var mailer = new SlowMailer();
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", Board)
            .UseSetting("Accounts:LoginAnswerTime", "00:00:01")
            .ConfigureTestServices(services => services.AddSingleton<IMailer>(mailer)));
        using var browser = Browser(app);
        // The first request of an application is slow by itself.
        await AskForCodeAsync(browser, "stranger@example.com");
        var started = System.Diagnostics.Stopwatch.StartNew();
        await AskForCodeAsync(browser, Board);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3));

        Assert.False(mailer.IsDone);
        await app.DisposeAsync();
        Assert.True(mailer.IsDone);
    }

    private sealed class SlowMailer : IMailer
    {
        public bool IsDone { get; private set; }

        public async Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            IsDone = true;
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
    public async Task Signing_out_ends_every_session_also_a_copied_cookie()
    {
        await using var app = await AppAsync();
        using var copy = await SignedInAsync(app, Board);
        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(copy));
        await browser.PostAsync("/api/logout", null, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(copy));
    }

    [Fact]
    public async Task Signing_out_twice_at_once_works()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => browser.PostAsync("/api/logout", null, Cancel)));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task Signing_out_without_a_membership_ends_the_sessions_for_when_it_comes_back()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        app.Clock.Now = new(2027, 12, 20, 12, 0, 0, TimeSpan.Zero);
        using var copy = await SignedInAsync(app, Nils);
        using var browser = await SignedInAsync(app, Nils);
        app.Clock.Now = new(2028, 1, 2, 12, 0, 0, TimeSpan.Zero);
        await browser.PostAsync("/api/logout", null, Cancel);
        await AddFamilyAsync(app, season: 2028);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(copy));
    }

    [Fact]
    public async Task A_cookie_from_an_older_version_is_refused_and_not_a_fault()
    {
        await using var app = await AppAsync();
        using var _ = await SignedInAsync(app, Board);
        var account = await app.InDbAsync(db => db.Set<Account>().SingleAsync(Cancel));
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
            [
                new(ClaimTypes.NameIdentifier, account.Id.ToString()), new("stamp", account.SecurityStamp!),
                new("signed_in_at", app.Clock.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            ], scheme)), scheme);
        using var browser = Browser(app);
        browser.DefaultRequestHeaders.Add("Cookie", $"__Host-session={app.Service<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme).TicketDataFormat.Protect(ticket)}");
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task A_save_that_began_before_a_sign_in_does_not_undo_its_time()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        await using var scope = app.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();
        var loaded = (await accounts.FindByEmailAsync(Board))!;
        app.Clock.Now += TimeSpan.FromDays(1);
        using var second = await SignedInAsync(app, Board);
        Assert.False((await accounts.UpdateSecurityStampAsync(loaded)).Succeeded);
        Assert.Equal(app.Clock.Now, (await app.InDbAsync(db => db.Set<Account>().SingleAsync(Cancel))).LastSignInAt);
    }

    [Fact]
    public async Task One_address_cannot_use_up_everyones_mail()
    {
        await using var app = await AppAsync();
        for (var hour = 0; hour < 6; hour++)
        {
            for (var i = 0; i < LoginCode.MaxPerHour; i++)
                await AskAsync(Board);
            app.Clock.Now += TimeSpan.FromHours(1);
        }
        var mailer = app.Service<FakeMailer>();
        Assert.Equal(LoginCode.MaxPerDay, mailer.Mails.Count);
        await AskAsync("other@example.com");
        Assert.Equal("other@example.com", mailer.Mails.Last().To);
        app.Clock.Now += TimeSpan.FromDays(1);
        await AskAsync(Board);
        Assert.Equal(Board, mailer.Mails.Last().To);

        // Past the limit for each visitor, which someone with many addresses is.
        async Task AskAsync(string address)
        {
            await using var scope = app.Services.CreateAsyncScope();
            Assert.Null(await scope.ServiceProvider.GetRequiredService<RequestLoginCode>().RunAsync(address, Cancel));
        }
    }

    [Fact]
    public async Task An_address_that_only_looks_the_same_does_not_open_the_account()
    {
        const string Lookalike = "ro\u017f@example.com";
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", $"ros@example.com,{Lookalike}"));
        using var owner = await SignedInAsync(app, "ros@example.com");
        using var other = Browser(app);
        await AskForCodeAsync(other, Lookalike);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(other, Lookalike, LastCode(app))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(other));
    }

    [Fact]
    public async Task Who_has_paid_for_two_years_is_listed_once()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        app.Clock.Now = new(2027, 12, 10, 12, 0, 0, TimeSpan.Zero);
        await AddFamilyAsync(app, season: 2028, lastName: "svensson");
        using var browser = await SignedInAsync(app, Nils);
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        Assert.Equal(["Nils", "Olle"], me.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("firstName").GetString()));
    }

    [Theory]
    [InlineData("/api/login/code")]
    [InlineData("/api/login")]
    public async Task An_address_with_control_characters_is_refused(string path)
    {
        await using var app = await AppAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Browser(app).PostAsJsonAsync(path, new { email = "a\0@b.se", code = "123456" }, Cancel)).StatusCode);
    }

    [Fact]
    public async Task Starting_does_not_wait_for_the_keys_in_the_database()
    {
        await using var app = await AppAsync();
        Assert.Equal(HttpStatusCode.OK, (await Browser(app).GetAsync("/health", Cancel)).StatusCode);
        Assert.Equal(0, await app.InDbAsync(db => db.Set<DataProtectionKey>().CountAsync(Cancel)));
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
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:KeyCertificate", NewCertificate()));
        app.Service<CodeProtector>().Protect("123456");
        var xml = (await app.InDbAsync(db => db.Set<DataProtectionKey>().SingleAsync(Cancel))).Xml!;
        Assert.Contains("EncryptedData", xml);
        Assert.DoesNotContain("<value>", xml);
    }

    [Fact]
    public async Task What_was_encrypted_can_be_read_after_a_restart_and_with_a_new_certificate()
    {
        var (old, next, last) = (NewCertificate(), NewCertificate(), NewCertificate());
        await using var first = await platform.AppAsync(host => host.UseSetting("Accounts:KeyCertificate", old));
        var secret = first.Service<CodeProtector>().Protect("123456");
        var database = first.Service<IConfiguration>()["ConnectionStrings:Database"]!;

        Assert.Equal("123456", await ReadAsync(old, previous: ""));
        Assert.Equal("123456", await ReadAsync(next, previous: old));
        Assert.Equal("123456", await ReadAsync(last, previous: $"{next}, {old}"));
        Assert.Null(await ReadAsync(next, previous: ""));

        async Task<string?> ReadAsync(string current, string previous)
        {
            await using var app = await platform.AppAsync(host => host.UseSetting("ConnectionStrings:Database", database)
                .UseSetting("Accounts:KeyCertificate", current).UseSetting("Accounts:PreviousKeyCertificates", previous));
            return app.Service<CodeProtector>().Unprotect(secret);
        }
    }

    /// <summary>One that has expired: nobody but us needs to trust it.</summary>
    private static string NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));
    }
}
