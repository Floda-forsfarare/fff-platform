using System.Net;
using System.Net.Http.Json;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fff.Platform.Tests.Accounts.LoginTests;

namespace Fff.Platform.Tests.Accounts;

public sealed class PasswordTests(PlatformFixture platform)
{
    private const string Good = "stol moln tretton gurka";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<TestApp> AppAsync() => platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", Board));

    private static Task<HttpResponseMessage> SetAsync(HttpClient browser, string? password) => browser.PostAsJsonAsync("/api/me/password", new { password }, Cancel);

    private static Task<HttpResponseMessage> PasswordLoginAsync(HttpClient browser, string email, string? password) =>
        browser.PostAsJsonAsync("/api/login/password", new { email, password }, Cancel);

    private static async Task<string> CodeOfAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Code;

    [Fact]
    public async Task A_password_chosen_after_the_first_sign_in_works_from_then_on()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(browser, Good)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(browser));

        using var other = Browser(app);
        Assert.Equal(HttpStatusCode.NoContent, (await PasswordLoginAsync(other, "Nils@example.com", Good)).StatusCode);
        Assert.Contains("\"hasPassword\":true", await other.GetStringAsync("/api/me", Cancel));
    }

    [Fact]
    public async Task A_new_password_ends_the_other_sessions()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var lost = await SignedInAsync(app, Nils);
        using var mine = await SignedInAsync(app, Nils);
        await SetAsync(mine, Good);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK), (await MeStatusAsync(lost), await MeStatusAsync(mine)));
    }

    [Fact]
    public async Task A_password_is_only_set_soon_after_signing_in()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        app.Clock.Now += TimeSpan.FromMinutes(11);
        var response = await SetAsync(browser, Good);
        Assert.Equal((HttpStatusCode.Forbidden, "sign_in_again"), (response.StatusCode, await CodeOfAsync(response)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("kort gurka")]
    [InlineData("password1234")]
    [InlineData("Sommar2027!!")]
    [InlineData("aaaaaaaaaaaaaa")]
    [InlineData("123456789012")]
    [InlineData("nils@example.com")]
    [InlineData("1qaz2wsx3edc")]
    [InlineData("q1w2e3r4t5y6")]
    [InlineData("zaq12wsxcde3")]
    [InlineData("qazwsxedcrfv")]
    [InlineData("monkey123456")]
    [InlineData("superman1234")]
    [InlineData("michael12345")]
    [InlineData("Stockholm2026")]
    [InlineData("flodaforsfarare")]
    public async Task A_weak_password_is_refused(string? password)
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        var response = await SetAsync(browser, password);
        Assert.Equal((HttpStatusCode.BadRequest, "weak_password"), (response.StatusCode, await CodeOfAsync(response)));
    }

    [Fact]
    public async Task The_answer_is_the_same_without_an_account_without_a_password_and_with_a_wrong_one()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var nils = await SignedInAsync(app, Nils);
        await SetAsync(nils, Good);
        using var maja = await SignedInAsync(app, "maja@example.com");

        using var browser = Browser(app);
        var answers = new List<string>();
        foreach (var (email, password) in new[] { (Nils, "wrong"), (Nils, null), ("maja@example.com", ""), ("stranger@example.com", Good), ("no address", Good) })
        {
            var response = await PasswordLoginAsync(browser, email, password);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            answers.Add(await response.Content.ReadAsStringAsync(Cancel));
        }
        Assert.Single(answers.Distinct());
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(browser));
    }

    [Fact]
    public async Task A_try_is_counted_for_any_address_so_the_time_does_not_tell_them_apart()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var nils = await SignedInAsync(app, Nils);
        await PasswordLoginAsync(Browser(app), Nils, Good);
        await PasswordLoginAsync(Browser(app), "stranger@example.com", Good);
        await PasswordLoginAsync(Browser(app), "stranger@example.com", Good);
        Assert.Equal([1, 2], await app.InDbAsync(db => db.Set<AttemptCount>().Select(count => count.Attempts).Order().ToListAsync(Cancel)));
    }

    [Fact]
    public async Task An_account_takes_ten_wrong_passwords_and_a_mailed_code_still_works()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        await SetAsync(browser, Good);
        var account = await app.InDbAsync(db => db.Set<Account>().SingleAsync(Cancel));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var limits = scope.ServiceProvider.GetRequiredService<AttemptLimits>();
            for (var i = 0; i < 10; i++)
                Assert.True(await limits.TakePasswordAsync(account, Cancel));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await PasswordLoginAsync(Browser(app), Nils, Good)).StatusCode);
        using var withCode = await SignedInAsync(app, Nils);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(withCode));

        app.Clock.Now += TimeSpan.FromMinutes(15);
        Assert.Equal(HttpStatusCode.NoContent, (await PasswordLoginAsync(Browser(app), Nils, Good)).StatusCode);
        Assert.Equal(0, await app.InDbAsync(db => db.Set<AttemptCount>().CountAsync(Cancel)));
    }

    [Fact]
    public async Task A_password_gives_nothing_when_the_membership_is_over()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        await SetAsync(browser, Good);
        app.Clock.Now = new(2028, 1, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("wrong_password", await CodeOfAsync(await PasswordLoginAsync(Browser(app), Nils, Good)));
    }

    [Fact]
    public async Task Two_sign_ins_at_once_both_work()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        await SetAsync(browser, Good);
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PasswordLoginAsync(Browser(app), Nils, Good)));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode));
    }
}
