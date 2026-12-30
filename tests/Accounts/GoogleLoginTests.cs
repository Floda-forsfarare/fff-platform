using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fff.Platform.Accounts;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fff.Platform.Tests.Accounts.LoginTests;

namespace Fff.Platform.Tests.Accounts;

public sealed class GoogleLoginTests(PlatformFixture platform)
{
    private const string Page = $"{TestApp.Site}/logga-in";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed class FakeGoogle(string email, bool verified, string? hd) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage
            {
                Content = request.RequestUri!.AbsoluteUri == GoogleDefaults.TokenEndpoint
                    ? JsonContent.Create(new { access_token = "token", token_type = "Bearer" })
                    : JsonContent.Create(new { sub = "1", email, email_verified = verified, hd }),
            });
    }

    private Task<TestApp> AppAsync(string email, bool verified = true, string? hd = "example.com") => platform.AppAsync(host => host
        .UseSetting("Accounts:BoardEmails", $"{Board},karin@example.com")
        .UseSetting("GoogleLogin:ClientId", "client").UseSetting("GoogleLogin:ClientSecret", "secret").UseSetting("GoogleLogin:LoginPage", Page)
        .ConfigureTestServices(services => services.Configure<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(GoogleDefaults.AuthenticationScheme, google => google.BackchannelHttpHandler = new FakeGoogle(email, verified, hd))));

    private static async Task<Dictionary<string, string>> StartAsync(HttpClient browser)
    {
        var response = await browser.GetAsync("/api/login/google", Cancel);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("accounts.google.com", response.Headers.Location!.Host);
        return QueryHelpers.ParseQuery(response.Headers.Location.Query).ToDictionary(q => q.Key, q => q.Value.ToString());
    }

    private static async Task<string> ReturnAsync(HttpClient browser, string state)
    {
        var response = await browser.GetAsync($"/api/login/google/callback?code=x&state={Uri.EscapeDataString(state)}", Cancel);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.OriginalString;
    }

    [Fact]
    public async Task A_member_signs_in_with_google_to_the_same_account_as_with_a_code()
    {
        await using var app = await AppAsync("Nils@Example.com");
        await AddFamilyAsync(app);
        using var withCode = await SignedInAsync(app, Nils);

        using var browser = Browser(app);
        var question = await StartAsync(browser);
        Assert.Equal(("openid email", "https://api.example/api/login/google/callback"), (question["scope"], question["redirect_uri"]));
        Assert.Equal("select_account", question["prompt"]);
        Assert.Equal($"{Page}?google=ok", await ReturnAsync(browser, question["state"]));
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        Assert.Equal((Nils, "member"), (me.GetProperty("email").GetString(), me.GetProperty("role").GetString()));
        Assert.Equal(1, await app.InDbAsync(db => db.Set<Account>().CountAsync(Cancel)));
    }

    [Fact]
    public async Task The_board_still_needs_its_second_factor()
    {
        await using var app = await AppAsync(Board);
        using var browser = Browser(app);
        await ReturnAsync(browser, (await StartAsync(browser))["state"]);
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        Assert.Equal(("member", "set_up"), (me.GetProperty("role").GetString(), me.GetProperty("secondFactor").GetString()));
    }

    [Fact]
    public async Task A_google_sign_in_is_not_enough_to_change_how_one_signs_in()
    {
        await using var app = await AppAsync(Board);
        using var browser = Browser(app);
        await ReturnAsync(browser, (await StartAsync(browser))["state"]);

        // Google may only have reused its own open session, so no credential need have been shown.
        var password = await browser.PostAsJsonAsync("/api/me/password", new { password = "stol moln tretton gurka" }, Cancel);
        var authenticator = await browser.PostAsync("/api/me/authenticator", null, Cancel);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (password.StatusCode, authenticator.StatusCode));
    }

    [Theory]
    [InlineData(Board, false, "example.com")]
    [InlineData("stranger@example.com", true, "example.com")]
    // Neither Gmail nor a domain that Google runs: the mailbox may have changed hands since Google saw it.
    [InlineData(Board, true, null)]
    // The Kelvin sign is a "k" in lower case.
    [InlineData("\u212Aarin@example.com", true, "example.com")]
    public async Task An_address_that_is_not_verified_or_no_members_gets_no_session(string email, bool verified, string? hd)
    {
        await using var app = await AppAsync(email, verified, hd);
        using var browser = Browser(app);
        Assert.Equal($"{Page}?google=failed", await ReturnAsync(browser, (await StartAsync(browser))["state"]));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
        Assert.Equal(0, await app.InDbAsync(db => db.Set<Account>().CountAsync(Cancel)));
    }

    [Fact]
    public async Task Saying_no_to_google_leads_back_to_the_site()
    {
        await using var app = await AppAsync(Board);
        using var browser = Browser(app);
        var state = (await StartAsync(browser))["state"];
        var response = await browser.GetAsync($"/api/login/google/callback?error=access_denied&state={Uri.EscapeDataString(state)}", Cancel);
        Assert.Equal($"{Page}?google=failed", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_callback_is_limited_and_its_cookie_bound_to_this_host()
    {
        await using var app = await AppAsync(Board);
        using var browser = Browser(app);
        var cookie = Assert.Single((await browser.GetAsync("/api/login/google", Cancel)).Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("__Host-google-", cookie);
        Assert.Contains("path=/;", cookie);

        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/api/login/google/callback", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.GetAsync("/api/login/google/callback", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task An_answer_to_another_browsers_question_signs_nobody_in()
    {
        await using var app = await AppAsync(Board);
        var state = (await StartAsync(Browser(app)))["state"];
        using var victim = Browser(app);
        Assert.Equal($"{Page}?google=failed", await ReturnAsync(victim, state));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(victim));
    }

    [Fact]
    public async Task Without_settings_it_is_off_and_with_half_of_them_the_start_stops()
    {
        await using var app = await platform.AppAsync();
        var response = await Browser(app).GetAsync("/api/login/google", Cancel);
        Assert.Equal((HttpStatusCode.NotFound, "google_off"), (response.StatusCode, (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Code));

        Assert.Contains("ClientSecret", await TestApp.SettingsErrorAsync(builder => builder.AddAccounts(), ("ExternalServices:Fake", "true"), ("GoogleLogin:ClientId", "client"), ("GoogleLogin:LoginPage", Page)));
    }
}
