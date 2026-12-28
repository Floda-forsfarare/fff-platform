using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fff.Platform.ClubhouseKeys.Infrastructure;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Membership;
using Fff.Platform.Membership.Core;
using Fff.Platform.Membership.Infrastructure;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Stripe;

namespace Fff.Platform.Tests.Membership;

public sealed class SignupTests(PlatformFixture platform)
{
    private const string Nils = "19850314-2393";
    private const string Maja = "20120607-2389";
    private const string Olle = "20170102-2384";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static JsonObject Person(string firstName = "Nils", string personnummer = Nils, string email = "nils@example.com", string phone = "070-174 06 05", bool gym = false, bool isChild = false) => new()
    {
        ["firstName"] = firstName,
        ["lastName"] = "Svensson",
        ["personnummer"] = personnummer,
        ["birthYear"] = 0,
        ["email"] = email,
        ["phone"] = phone,
        ["gym"] = gym,
        ["tavlingslicens"] = false,
        ["wantsPaddling"] = true,
        ["paddlingGroups"] = new JsonArray("strommare"),
        ["guardianName"] = isChild ? "Nils Svensson" : "",
        ["guardianContact"] = isChild ? "070-174 06 06" : "",
    };

    private static JsonObject Signup(string plan, params JsonNode[] people) => new()
    {
        ["slug"] = "floda-forsfarare",
        ["planCode"] = plan,
        ["stadgarConsent"] = true,
        ["stadningConsent"] = true,
        ["payLater"] = false,
        ["people"] = new JsonArray(people),
    };

    private static JsonObject Family() => Signup("familj", Person(gym: true), Person("Maja", Maja, "Maja@Example.com", "", gym: true, isChild: true), Person("Olle", Olle, "", "", isChild: true));

    private static Task<HttpResponseMessage> SendAsync(TestApp app, JsonObject signup) => app.CreateClient().PostAsJsonAsync("/api/signup", signup, Cancel);

    private static async Task<HttpResponseMessage> WebhookAsync(TestApp app, string checkout, Guid household, int kr, string signature = FakeMembershipServices.Signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent($"{checkout},{household},{kr}"), Headers = { { "Stripe-Signature", signature } } };
        return await app.CreateClient().SendAsync(request, Cancel);
    }

    private static Task<List<Household>> HouseholdsAsync(TestApp app) => app.InDbAsync(db => db.Set<Household>().Include(h => h.People).ToListAsync(Cancel));

    private static async Task<Household> SignedUpAsync(TestApp app, JsonObject signup)
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(app, signup)).StatusCode);
        return app.Service<FakeMembershipServices>().Checkouts.Last();
    }

    [Fact]
    public async Task The_offer_and_the_quote_match_the_sites_contract()
    {
        await using var app = await platform.AppAsync();
        var offer = await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/g/floda-forsfarare/offer", Cancel);
        Assert.Equal((2027, true, JsonValueKind.Null, JsonValueKind.Null),
            (offer.GetProperty("season").GetInt32(), offer.GetProperty("open").GetBoolean(), offer.GetProperty("manual").ValueKind, offer.GetProperty("stadgarUrl").ValueKind));
        Assert.Equal("""{"adult":800,"junior":400,"pensioner":800}""", offer.GetProperty("gymKr").GetRawText());
        Assert.Equal("""{"code":"junior","name":"Junior","priceKr":300,"household":false,"bornFrom":2008,"bornUntil":null}""", offer.GetProperty("plans")[1].GetRawText());

        var draft = new JsonObject { ["planCode"] = "senior", ["people"] = new JsonArray(new JsonObject { ["firstName"] = "", ["lastName"] = "", ["birthYear"] = 0, ["gym"] = true, ["tavlingslicens"] = false }) };
        var quote = await (await app.CreateClient().PostAsJsonAsync("/api/g/floda-forsfarare/quote", draft, Cancel)).Content.ReadAsStringAsync(Cancel);
        Assert.Contains("\"totalKr\":1250", quote);
        Assert.Contains("Gymaccess (vuxen)", quote);
    }

    [Fact]
    public async Task A_signup_is_priced_here_sealed_and_kept_unpaid()
    {
        await using var app = await platform.AppAsync();
        var signup = Family();
        signup["totalKr"] = 1;
        var answer = await (await SendAsync(app, signup)).Content.ReadFromJsonAsync<JsonElement>(Cancel);

        Assert.StartsWith("https://checkout.stripe.com/", answer.GetProperty("url").GetString());
        Assert.Equal(1800, answer.GetProperty("totalKr").GetInt32());
        var household = Assert.Single(await HouseholdsAsync(app));
        Assert.Equal((2027, 1800, null), (household.Season, household.Total.Kr, household.PaidAt));
        Assert.Equal(["Nils", "Maja", "Olle"], household.InOrder.Select(p => p.FirstName));
        Assert.Equal([800, 400, null], household.InOrder.Select(p => p.GymPrice?.Kr));
        Assert.Equal(["nils@example.com", "maja@example.com", "nils@example.com"], household.InOrder.Select(household.KeyAddressOf));
        Assert.Equal("46701740606", household.InOrder.Last().GuardianContact);
        var nils = household.InOrder.First();
        Assert.DoesNotContain("1985", nils.SealedPersonnummer);
        Assert.Equal("198503142393", app.Service<PersonnummerSealer>().Open(nils.SealedPersonnummer!, nils.Id).Digits);
        Assert.Empty(app.Service<FakeMailer>().Mails);
    }

    [Fact]
    public async Task What_the_form_must_fix_is_told_per_person()
    {
        await using var app = await platform.AppAsync();
        var signup = Signup("familj", Person(email: "", phone: ""), Person("Maja", Maja, "", ""), Person("Stina", Nils, "", "x"));
        signup["stadgarConsent"] = false;
        var response = await SendAsync(app, signup);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
        [
            "Du behöver godkänna stadgarna.",
            "Nils Svensson: huvudkontakten behöver e-post.",
            "Nils Svensson: huvudkontakten behöver mobilnummer.",
            "Maja Svensson: målsman (namn och kontakt) krävs för den som är under 18.",
            "Stina Svensson: e-post krävs från 18 år. Nyckeln till klubbhuset skickas dit.",
            "Stina Svensson: mobilnumret ser inte giltigt ut.",
            "Stina Svensson: samma personnummer finns två gånger.",
        ], (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Errors);
        Assert.Empty(await HouseholdsAsync(app));
    }

    [Theory]
    [InlineData("""{"slug":"floda-forsfarare"}""", 400)]
    [InlineData("""{"slug":"floda-forsfarare","planCode":"senior","people":[null]}""", 400)]
    [InlineData("""{"slug":"other-club"}""", 404)]
    [InlineData("not json", 400)]
    public async Task A_request_that_is_no_signup_is_refused(string body, int status)
    {
        await using var app = await platform.AppAsync();
        var response = await app.CreateClient().PostAsync("/api/signup", new StringContent(body, null, "application/json"), Cancel);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task An_empty_item_in_a_list_is_refused()
    {
        await using var app = await platform.AppAsync();
        var quote = new JsonObject { ["planCode"] = "senior", ["people"] = new JsonArray((JsonNode?)null) };
        Assert.Equal(HttpStatusCode.BadRequest, (await app.CreateClient().PostAsJsonAsync("/api/g/floda-forsfarare/quote", quote, Cancel)).StatusCode);

        var person = Person();
        person["paddlingGroups"] = new JsonArray((JsonNode?)null);
        var response = await SendAsync(app, Signup("senior", person));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Nils Svensson: okänd paddlingsgrupp."], (await response.Content.ReadFromJsonAsync<ErrorResponse>(Cancel))!.Errors);
    }

    [Fact]
    public async Task While_signup_is_closed_nothing_is_sold()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("Membership:SignupOpen", "false"));
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(app, Family())).StatusCode);
        Assert.False((await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/g/floda-forsfarare/offer", Cancel)).GetProperty("open").GetBoolean());
        Assert.Empty(app.Service<FakeMembershipServices>().Checkouts);
    }

    [Fact]
    public async Task A_payment_provider_that_is_down_leaves_nothing_behind()
    {
        await using var app = await platform.AppAsync();
        app.Service<FakeMembershipServices>().PaymentsAreDown = true;
        Assert.Equal(HttpStatusCode.BadGateway, (await SendAsync(app, Family())).StatusCode);
        Assert.Empty(await HouseholdsAsync(app));
    }

    [Fact]
    public async Task Paid_is_what_makes_the_signup_count()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("Membership:GymCode", "4711").UseSetting("Membership:GymBookingUrl", "https://booking.example/gym"));
        var household = await SignedUpAsync(app, Family());
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(app, "cs_1", household.Id, 1800)).StatusCode);

        Assert.NotNull(Assert.Single(await HouseholdsAsync(app)).PaidAt);
        var rows = app.Service<FakeMembershipServices>().Rows.ToList();
        Assert.All(rows, row => Assert.Equal(GoogleSignupSheet.Columns.Length, row.Count));
        Assert.Equal(["2026-12-28 11:00", household.Reference, 2027, "Familj", "Ja", "Nils", "Svensson", 1985, "nils@example.com", "46701740605", "", "", "Strömmare", "Nej", "Ja", 800, "nils@example.com", 1800, "Stripe 2026-12-28"], rows[0]);
        Assert.Equal(["Nej", "", "nils@example.com", ""], [rows[2][14], rows[2][15], rows[2][16], rows[2][17]]);
        Assert.DoesNotContain(rows.SelectMany(row => row), cell => cell.ToString()!.Contains("2393"));

        // One each for those with an address; the child without one shares.
        Assert.Equal(["maja@example.com", "nils@example.com"], app.Service<FakeDoorSystem>().Keys.Select(key => key.Address).Order());

        var (to, mail, _) = Assert.Single(app.Service<FakeMailer>().Mails);
        Assert.Equal(("nils@example.com", "Kvitto: medlemskap i Floda Forsfarare 2027"), (to, mail.Subject));
        Assert.Contains("Summa: 1800 kr", mail.Text);
        Assert.Contains("Koden är 4711", mail.Text);
        Assert.Contains("<a href=\"https://booking.example/gym\"", mail.Html);
        Assert.Equal("logo", Assert.Single(mail.Images).ContentId);
        // The gym's code is not kept with the queued mail.
        Assert.DoesNotContain("4711", (await app.InDbAsync(db => db.Set<OutboxMail>().SingleAsync(Cancel))).Payload);
    }

    [Fact]
    public async Task A_payment_told_many_times_at_once_counts_once()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => WebhookAsync(app, "cs_1", household.Id, 1800)));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        Assert.Equal(1, await app.InDbAsync(db => db.Set<Payment>().CountAsync(Cancel)));
        Assert.Single(app.Service<FakeMailer>().Mails);
        Assert.Equal(3, app.Service<FakeMembershipServices>().Rows.Count);
        Assert.Equal(2, app.Service<FakeDoorSystem>().Keys.Count);
    }

    [Fact]
    public async Task A_second_checkout_or_another_amount_is_recorded_and_changes_nothing_else()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        await WebhookAsync(app, "cs_1", household.Id, 1700);
        await WebhookAsync(app, "cs_2", household.Id, 1800);
        Assert.Equal(2, await app.InDbAsync(db => db.Set<Payment>().CountAsync(Cancel)));
        Assert.Single(app.Service<FakeMailer>().Mails);
    }

    [Fact]
    public async Task A_webhook_that_is_forged_or_about_nothing_we_know_changes_nothing()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        Assert.Equal(HttpStatusCode.BadRequest, (await WebhookAsync(app, "cs_1", household.Id, 1800, "forged")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(app, "cs_1", Guid.NewGuid(), 1800)).StatusCode);
        Assert.Null(Assert.Single(await HouseholdsAsync(app)).PaidAt);
        Assert.Empty(app.Service<FakeDoorSystem>().Keys);
        Assert.Equal(0, await app.InDbAsync(db => db.Set<Payment>().CountAsync(Cancel)));
    }

    [Fact]
    public async Task A_spreadsheet_that_is_down_does_not_stop_the_payment_and_gets_the_rows_later()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        var services = app.Service<FakeMembershipServices>();
        services.SheetIsDown = true;
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(app, "cs_1", household.Id, 1800)).StatusCode);
        Assert.Single(app.Service<FakeMailer>().Mails);

        services.SheetIsDown = false;
        app.Clock.Now += TimeSpan.FromHours(1);
        await app.RunHourlyJobsAsync();
        await app.RunHourlyJobsAsync();
        Assert.Equal(3, services.Rows.Count);
    }

    [Fact]
    public async Task Unpaid_signups_go_after_four_days_and_paid_ones_after_a_whole_year_without_membership()
    {
        await using var app = await platform.AppAsync();
        var paid = await SignedUpAsync(app, Family());
        await SignedUpAsync(app, Signup("senior", Person()));
        await WebhookAsync(app, "cs_1", paid.Id, 1800);

        app.Clock.Now += TimeSpan.FromDays(3.9);
        await app.RunHourlyJobsAsync();
        Assert.Equal(2, (await HouseholdsAsync(app)).Count);
        app.Clock.Now += TimeSpan.FromDays(0.2);
        await app.RunHourlyJobsAsync();
        Assert.Equal(paid.Id, Assert.Single(await HouseholdsAsync(app)).Id);

        app.Clock.Now = new(2028, 12, 31, 22, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        Assert.Single(await HouseholdsAsync(app));
        app.Clock.Now = new(2028, 12, 31, 23, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        Assert.Empty(Assert.Single(await HouseholdsAsync(app)).People);
    }

    [Fact]
    public async Task What_was_paid_is_kept_for_seven_years_after_the_people_are_gone()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        await WebhookAsync(app, "cs_1", household.Id, 1800);
        Task<int> PaymentsAsync() => app.InDbAsync(db => db.Set<Payment>().CountAsync(Cancel));

        app.Clock.Now = new(2034, 12, 31, 22, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        var kept = Assert.Single(await HouseholdsAsync(app));
        Assert.Equal((1800, 0, 1), (kept.Total.Kr, kept.People.Count, await PaymentsAsync()));
        app.Clock.Now = new(2034, 12, 31, 23, 0, 0, TimeSpan.Zero);
        await app.RunHourlyJobsAsync();
        Assert.Empty(await HouseholdsAsync(app));
        Assert.Equal(0, await PaymentsAsync());
    }

    [Fact]
    public async Task Ten_attempts_a_minute_per_visitor()
    {
        await using var app = await platform.AppAsync();
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(app, Signup("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendAsync(app, Signup("x"))).StatusCode);
    }

    [Fact]
    public void Ten_attempts_a_minute_per_email_however_it_is_written()
    {
        using var attempts = new SignupAttempts();
        for (var i = 0; i < 10; i++)
            Assert.True(attempts.Allows(Email.Parse("nils@example.com")!));
        Assert.False(attempts.Allows(Email.Parse("NILS@example.com")!));
        Assert.True(attempts.Allows(Email.Parse("maja@example.com")!));
    }

    [Fact]
    public async Task Stripe_is_asked_for_the_checkout_with_our_prices()
    {
        await using var app = await platform.AppAsync();
        var household = await SignedUpAsync(app, Family());
        string? form = null, key = null;
        using var http = new HttpClient(new StubHandler(async request =>
        {
            form = Uri.UnescapeDataString(await request.Content!.ReadAsStringAsync()).Replace('+', ' ');
            key = request.Headers.GetValues("Idempotency-Key").Single();
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"id":"cs_test_1","object":"checkout.session","url":"https://checkout.stripe.com/c/1"}""", null, "application/json") };
        }));

        Assert.Equal("https://checkout.stripe.com/c/1", await Stripe(http).CreateCheckoutAsync(household, Cancel));
        Assert.Equal($"checkout-{household.Id}", key);
        Assert.Contains($"metadata[household_id]={household.Id}", form);
        Assert.Contains("line_items[1][price_data][unit_amount]=80000", form);
        Assert.Contains("line_items[2][price_data][unit_amount]=40000", form);
        Assert.DoesNotContain("line_items[3]", form);
        Assert.Contains("allowed_payment_method_types[0]=card", form);
        Assert.DoesNotContain("allowed_payment_method_types[1]", form);
        Assert.DoesNotContain("2393", form);
    }

    [Theory]
    [InlineData("checkout.session.completed", "paid", false, true, typeof(PaidCheckout))]
    [InlineData("checkout.session.completed", "unpaid", false, true, typeof(OtherEvent))]
    [InlineData("checkout.session.completed", "paid", true, true, typeof(OtherEvent))]
    [InlineData("checkout.session.expired", "unpaid", false, true, typeof(OtherEvent))]
    [InlineData("checkout.session.completed", "paid", false, false, typeof(NotGenuine))]
    public void Only_a_genuine_paid_checkout_counts(string type, string status, bool live, bool signed, Type expected)
    {
        var id = Guid.NewGuid();
        var body = $$$"""{"id":"evt_1","object":"event","api_version":"{{{StripeConfiguration.ApiVersion}}}","type":"{{{type}}}","livemode":{{{(live ? "true" : "false")}}},"data":{"object":{"id":"cs_1","object":"checkout.session","payment_status":"{{{status}}}","currency":"sek","amount_total":180000,"metadata":{"household_id":"{{{id}}}"} } } }""";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(signed ? "whsec_test" : "other"), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
        using var http = new HttpClient();

        object? value = Stripe(http).Read(body, $"t={timestamp},v1={hash}") switch { PaidCheckout p => p, OtherEvent o => o, NotGenuine n => n };
        Assert.IsType(expected, value);
        if (value is PaidCheckout paid)
            Assert.Equal(new("cs_1", id, new(1800)), paid);
    }

    private static StripePayments Stripe(HttpClient http) => new(http, Options.Create(new Fff.Platform.Membership.StripeOptions
    {
        SecretKey = "sk_test_1",
        WebhookSecret = "whsec_test",
        SuccessUrl = "https://site.example/klart/",
        CancelUrl = "https://site.example/",
    }));
}
