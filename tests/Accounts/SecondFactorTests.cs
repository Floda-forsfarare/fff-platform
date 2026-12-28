using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Fff.Platform.Accounts.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fff.Platform.Tests.Accounts.LoginTests;

namespace Fff.Platform.Tests.Accounts;

public sealed class SecondFactorTests(PlatformFixture platform)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<TestApp> AppAsync() => platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", Board));

    /// <summary>
    /// What the app on the phone shows (RFC 6238), now or some half minutes on: a code works once, and up to
    /// two steps early. Identity reads the real clock, not the test's.
    /// </summary>
    private static string AppCode(string key, int step = 0)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(key.Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var secret = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) + step);
#pragma warning disable CA5350 // The standard, and every app, uses SHA-1.
        var hash = HMACSHA1.HashData(secret, counter);
#pragma warning restore CA5350
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15)) & int.MaxValue;
        return (number % 1_000_000).ToString("D6");
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient browser) => browser.PostAsync("/api/me/authenticator", null, Cancel);

    private static Task<HttpResponseMessage> EnterAsync(HttpClient browser, string code) => browser.PostAsJsonAsync("/api/me/second-factor", new { code }, Cancel);

    private static async Task<(string Key, string[] RecoveryCodes)> SetUpAsync(HttpClient browser)
    {
        var key = (await (await StartAsync(browser)).Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("key").GetString()!;
        var confirmed = await browser.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = AppCode(key) }, Cancel);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        return (key, [.. (await confirmed.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!)]);
    }

    private static async Task<(string?, string?)> StateAsync(HttpClient browser)
    {
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me", Cancel);
        return (me.GetProperty("role").GetString(), me.GetProperty("secondFactor").GetString());
    }

    [Fact]
    public async Task The_board_has_a_members_rights_until_the_app_is_set_up()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(("member", "set_up"), await StateAsync(browser));
        var (_, recoveryCodes) = await SetUpAsync(browser);
        Assert.Equal(8, recoveryCodes.Distinct().Count());
        Assert.Equal(("board", "done"), await StateAsync(browser));
    }

    [Fact]
    public async Task The_next_sign_in_needs_a_code_from_the_app()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var (key, _) = await SetUpAsync(first);

        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(("member", "enter_code"), await StateAsync(browser));
        // Whoever has only the mail must not be able to replace the app.
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = AppCode(key) }, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(browser, "12")).StatusCode);
        Assert.Equal(("member", "enter_code"), await StateAsync(browser));

        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(browser, AppCode(key, 1))).StatusCode);
        Assert.Equal(("board", "done"), await StateAsync(browser));
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var (_, codes) = await SetUpAsync(first);
        using var second = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(second, codes[0].ToLowerInvariant())).StatusCode);
        Assert.Equal(("board", "done"), await StateAsync(second));
        using var third = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(third, codes[0])).StatusCode);
    }

    [Fact]
    public async Task Five_wrong_codes_lock_the_second_factor_for_an_hour()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var (key, _) = await SetUpAsync(first);
        using var browser = await SignedInAsync(app, Board);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(browser, "12")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await EnterAsync(browser, AppCode(key, 1))).StatusCode);
        app.Clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(browser, AppCode(key, 1))).StatusCode);
    }

    [Fact]
    public async Task Changing_the_app_needs_a_recent_sign_in_and_ends_the_other_sessions()
    {
        await using var app = await AppAsync();
        using var other = await SignedInAsync(app, Board);
        using var browser = await SignedInAsync(app, Board);
        var (old, _) = await SetUpAsync(browser);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeStatusAsync(other));

        var (key, _) = await SetUpAsync(browser);
        Assert.NotEqual(old, key);
        app.Clock.Now += TimeSpan.FromMinutes(11);
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
        Assert.Equal(("board", "done"), await StateAsync(browser));
    }

    [Fact]
    public async Task An_abandoned_change_of_app_does_not_open_a_new_first_setup()
    {
        await using var app = await AppAsync();
        using var owner = await SignedInAsync(app, Board);
        await SetUpAsync(owner);
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(owner)).StatusCode);

        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(("member", "enter_code"), await StateAsync(browser));
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
    }

    [Fact]
    public async Task The_old_app_works_until_the_new_one_is_confirmed()
    {
        await using var app = await AppAsync();
        using var owner = await SignedInAsync(app, Board);
        var (old, _) = await SetUpAsync(owner);
        var key = (await (await StartAsync(owner)).Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("key").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = "12" }, Cancel)).StatusCode);

        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(browser, AppCode(old, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = AppCode(key) }, Cancel)).StatusCode);
        using var next = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(next, AppCode(old, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(next, AppCode(key, 1))).StatusCode);
    }

    [Fact]
    public async Task The_first_setup_needs_a_recent_sign_in()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        var key = (await (await StartAsync(browser)).Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("key").GetString()!;
        app.Clock.Now += TimeSpan.FromMinutes(11);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = AppCode(key) }, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
        Assert.Equal(("member", "set_up"), await StateAsync(browser));
    }

    [Fact]
    public async Task The_first_setup_needs_a_mailed_code_and_not_only_a_password()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        const string password = "stol moln tretton gurka";
        Assert.Equal(HttpStatusCode.NoContent, (await first.PostAsJsonAsync("/api/me/password", new { password }, Cancel)).StatusCode);
        using var browser = Browser(app);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/login/password", new { email = Board, password }, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
        // The first session is still one with a code, though the password started it anew.
        await SetUpAsync(first);
    }

    [Fact]
    public async Task A_code_from_the_app_works_once()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var (key, _) = await SetUpAsync(first);
        var code = AppCode(key, 1);
        using var second = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(second, code)).StatusCode);
        using var third = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(third, code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(third, $"0{code}")).StatusCode);
    }

    [Fact]
    public async Task The_last_recovery_code_gives_new_ones()
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        var (_, codes) = await SetUpAsync(first);
        foreach (var code in codes[1..])
        {
            Assert.Empty(await UseAsync(code));
            app.Clock.Now += TimeSpan.FromHours(1);
        }
        var next = await UseAsync(codes[0]);
        Assert.Equal(8, next.Except(codes).Count());
        Assert.Empty(await UseAsync(next[0]));

        async Task<string[]> UseAsync(string code)
        {
            using var browser = await SignedInAsync(app, Board);
            var response = await EnterAsync(browser, code);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(("board", "done"), await StateAsync(browser));
            return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("recoveryCodes").EnumerateArray().Select(item => item.GetString()!)];
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task An_empty_code_is_a_wrong_code(string? code)
    {
        await using var app = await AppAsync();
        using var first = await SignedInAsync(app, Board);
        await SetUpAsync(first);
        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/me/second-factor", new { code }, Cancel)).StatusCode);
    }

    [Fact]
    public async Task An_account_takes_twenty_wrong_codes_a_day()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        var account = await app.InDbAsync(db => db.Set<Account>().SingleAsync(Cancel));
        await using var scope = app.Services.CreateAsyncScope();
        var limits = scope.ServiceProvider.GetRequiredService<AttemptLimits>();
        var taken = 0;
        for (var hour = 0; hour < 6; hour++, app.Clock.Now += TimeSpan.FromHours(1))
            for (var i = 0; i < 6; i++)
                taken += await limits.TakeSecondFactorAsync(account, Cancel) ? 1 : 0;
        Assert.Equal(20, taken);
        app.Clock.Now += TimeSpan.FromDays(1);
        Assert.True(await limits.TakeSecondFactorAsync(account, Cancel));
    }

    [Fact]
    public async Task A_change_of_app_that_fails_half_way_changes_nothing()
    {
        await using var app = await AppAsync();
        using var owner = await SignedInAsync(app, Board);
        var (old, _) = await SetUpAsync(owner);
        var key = (await (await StartAsync(owner)).Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("key").GetString()!;
        await app.InDbAsync(db => db.Database.ExecuteSqlRawAsync("""
            create function fail() returns trigger language plpgsql as $$ begin raise exception 'broken'; end $$;
            create trigger fail before update on account_token for each row when (new.name = 'RecoveryCodes') execute function fail();
            """, Cancel));
        Assert.Equal(HttpStatusCode.InternalServerError, (await owner.PostAsJsonAsync("/api/me/authenticator/confirm", new { code = AppCode(key) }, Cancel)).StatusCode);

        Assert.Equal(("board", "done"), await StateAsync(owner));
        using var browser = await SignedInAsync(app, Board);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnterAsync(browser, AppCode(key, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EnterAsync(browser, AppCode(old, 1))).StatusCode);
    }

    [Fact]
    public async Task A_member_has_no_second_factor()
    {
        await using var app = await AppAsync();
        await AddFamilyAsync(app);
        using var browser = await SignedInAsync(app, Nils);
        Assert.Equal(("member", "not_needed"), await StateAsync(browser));
        Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(browser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await EnterAsync(browser, "123456")).StatusCode);
    }

    [Fact]
    public async Task The_key_and_the_recovery_codes_are_not_readable_in_the_database()
    {
        await using var app = await AppAsync();
        using var browser = await SignedInAsync(app, Board);
        var (key, codes) = await SetUpAsync(browser);
        var stored = await app.InDbAsync(db => db.Set<IdentityUserToken<Guid>>().Select(token => token.Value!).ToListAsync(Cancel));
        Assert.Equal(2, stored.Count);
        Assert.All(stored, value => Assert.All([key, .. codes], secret => Assert.DoesNotContain(secret, value)));
    }
}
