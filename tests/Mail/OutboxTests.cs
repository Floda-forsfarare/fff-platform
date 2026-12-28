using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fff.Platform.FaultReports;
using Fff.Platform.FaultReports.Core;
using Fff.Platform.Mail;
using Fff.Platform.Mail.Core;
using Fff.Platform.Mail.Infrastructure;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Tests.Mail;

public sealed class OutboxTests(PlatformFixture platform)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static async Task QueueAsync(TestApp app, int count = 1)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var mailbox = scope.ServiceProvider.GetRequiredService<IMailbox>();
        for (var i = 0; i < count; i++)
            mailbox.Queue(Email.Parse($"member{i}@example.com")!, FaultReportMail.TemplateName,
                new FaultReportMailPayload("FEL-1", "Lampa", "", [], null, null, true), FaultReportsJson.Default.FaultReportMailPayload);
        await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().SaveChangesAsync(Cancel);
    }

    private static Task<OutboxMail> MailAsync(TestApp app) => app.InDbAsync(db => db.Set<OutboxMail>().SingleAsync(Cancel));

    [Fact]
    public async Task A_queued_mail_is_sent_once_under_its_own_key()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app);

        await app.RunHourlyJobsAsync();
        await app.RunHourlyJobsAsync();

        var (to, _, key) = Assert.Single(app.Service<FakeMailer>().Mails);
        var mail = await MailAsync(app);
        Assert.Equal("member0@example.com", to);
        Assert.Equal($"outbox_mail/{mail.Id}", key);
        Assert.Equal(MailStatus.Sent, mail.Status);
    }

    [Fact]
    public async Task Two_passes_at_once_never_take_the_same_mail()
    {
        await using var app = await platform.AppAsync();
        // Many rounds, since one alone can miss passes that collide. Not through the hourly job, whose
        // lease would keep them apart.
        for (var round = 1; round <= 30; round++)
        {
            await QueueAsync(app, 2);
            await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => PassAsync(app, Cancel), Cancel)));
            Assert.Equal(2 * round, app.Service<FakeMailer>().Mails.Count);
        }
        Assert.Equal(60, app.Service<FakeMailer>().Mails.Select(m => m.Key).Distinct().Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pass_cut_short_costs_only_the_mail_in_flight_an_attempt(bool duringTheCall)
    {
        using var deadline = new CancellationTokenSource();
        await using var app = await platform.AppAsync(host => host.ConfigureTestServices(services =>
        {
            if (duringTheCall)
                services.AddSingleton<IMailer>(new CutShortMailer(deadline));
            else
                services.ConfigureDbContext<PlatformDbContext>(options => options.AddInterceptors(new CutShortSave(deadline)));
        }));
        await QueueAsync(app, 3);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PassAsync(app, deadline.Token));

        var mails = await app.InDbAsync(db => db.Set<OutboxMail>().ToListAsync(Cancel));
        Assert.Equal(duringTheCall ? 0 : 1, mails.Count(mail => mail.Status == MailStatus.Sent));
        Assert.Equal(duringTheCall ? new[] { 0, 0, 1 } : new[] { 0, 0 }, mails.Where(mail => mail.Status == MailStatus.Pending).Select(mail => mail.Attempts).Order());
    }

    private static async Task PassAsync(TestApp app, CancellationToken cancellationToken)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SendDueMail>().RunAsync(cancellationToken);
    }

    /// <summary>The time is up while the provider has the mail.</summary>
    private sealed class CutShortMailer(CancellationTokenSource deadline) : IMailer
    {
        public async Task<SendOutcome> SendAsync(string to, RenderedMail mail, string idempotencyKey, CancellationToken cancellationToken)
        {
            await deadline.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new Sent();
        }
    }

    /// <summary>The time is up while the outcome of a mail is saved.</summary>
    private sealed class CutShortSave(CancellationTokenSource deadline) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<OutboxMail>().Any(mail => mail.State == EntityState.Modified))
                await deadline.CancelAsync();
            return result;
        }
    }

    [Fact]
    public async Task A_failure_waits_longer_each_time_and_gives_up_after_eight()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app);
        app.Service<FakeMailer>().Outcome = new TryLater("no answer for member0@example.com");

        await app.RunHourlyJobsAsync();
        var first = await MailAsync(app);
        Assert.Equal((MailStatus.Pending, app.Clock.Now.AddMinutes(1), "no answer for [email]"), (first.Status, first.NextAttemptAt, first.LastError));

        for (var i = 0; i < 10; i++)
        {
            app.Clock.Now += TimeSpan.FromHours(6);
            await app.RunHourlyJobsAsync();
        }
        var last = await MailAsync(app);
        Assert.Equal((MailStatus.Failed, 8), (last.Status, last.Attempts));
    }

    [Fact]
    public async Task A_pause_makes_every_mail_wait_and_costs_no_attempt()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app, 3);
        var until = app.Clock.Now.AddHours(2);
        app.Service<FakeMailer>().Outcome = new Paused(until, "quota", NeedsPerson: false);

        await app.RunHourlyJobsAsync();

        var mails = await app.InDbAsync(db => db.Set<OutboxMail>().ToListAsync(Cancel));
        Assert.All(mails, m => Assert.Equal((MailStatus.Pending, 0, until), (m.Status, m.Attempts, m.NextAttemptAt)));
    }

    [Fact]
    public async Task The_days_budget_holds_and_the_rest_goes_the_next_day()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app, 90);
        for (var i = 0; i < 8; i++)
            await app.RunHourlyJobsAsync();
        Assert.Equal(70, app.Service<FakeMailer>().Mails.Count);

        app.Clock.Now += TimeSpan.FromDays(1);
        await app.RunHourlyJobsAsync();
        Assert.Equal(90, app.Service<FakeMailer>().Mails.Count);
    }

    [Fact]
    public async Task Mail_left_by_a_pass_that_died_does_not_use_up_the_budget()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app, SendDueMail.DailyBudget);
        await app.InDbAsync(db => db.Database.ExecuteSqlAsync($"update outbox_mail set status = 'Sending'", Cancel));
        await app.RunHourlyJobsAsync();
        Assert.Equal(20, app.Service<FakeMailer>().Mails.Count);
    }

    [Fact]
    public async Task Part_of_the_budget_is_kept_for_mail_someone_waits_for()
    {
        await using var app = await platform.AppAsync(host => host.UseSetting("Accounts:BoardEmails", "board@example.com"));
        await QueueAsync(app, SendDueMail.DailyBudget);
        for (var i = 0; i < 6; i++)
            await app.RunHourlyJobsAsync();
        var mailer = app.Service<FakeMailer>();
        Assert.Equal(SendDueMail.DailyBudget - SendDueMail.UrgentReserve, mailer.Mails.Count);
        await app.CreateClient().PostAsJsonAsync("/api/login/code", new { email = "board@example.com" }, Cancel);
        Assert.Equal("board@example.com", mailer.Mails.Last().To);
    }

    [Fact]
    public async Task Settled_mail_is_deleted_after_thirty_days()
    {
        await using var app = await platform.AppAsync();
        await QueueAsync(app);
        await app.RunHourlyJobsAsync();
        app.Clock.Now += TimeSpan.FromDays(31);
        await app.RunHourlyJobsAsync();
        Assert.Equal(0, await app.InDbAsync(db => db.Set<OutboxMail>().CountAsync(Cancel)));
    }

    [Theory]
    [InlineData(200, "{}", typeof(Sent))]
    [InlineData(422, """{"name":"validation_error","message":"nobody@example.com"}""", typeof(Refused))]
    [InlineData(429, """{"name":"daily_quota_exceeded"}""", typeof(Paused))]
    [InlineData(403, """{"name":"invalid_api_key"}""", typeof(Paused))]
    [InlineData(500, "not json", typeof(TryLater))]
    [InlineData(409, """{"name":"concurrent_idempotent_requests"}""", typeof(TryLater))]
    public async Task Resend_answers_are_read(int status, string body, Type expected)
    {
        HttpRequestMessage? sent = null;
        string? json = null;
        using var http = new HttpClient(new StubHandler(async request =>
        {
            (sent, json) = (request, await request.Content!.ReadAsStringAsync());
            return new((HttpStatusCode)status) { Content = new StringContent(body, null, "application/json") };
        }));
        var mailer = new ResendMailer(http, Options.Create(new ResendOptions { ApiKey = "key" }),
            Options.Create(new MailOptions { From = "Klubben <a@example.com>", ReplyTo = "b@example.com" }), new TestClock());

        var outcome = await mailer.SendAsync("nobody@example.com", new("Å", "text", "<p>html</p>"), "outbox_mail/1", Cancel);

        object? value = outcome switch { Sent s => s, Refused r => r, Paused p => p, TryLater t => t };
        Assert.IsType(expected, value);
        Assert.DoesNotContain("nobody@", value.ToString());
        Assert.Equal("outbox_mail/1", sent!.Headers.GetValues("Idempotency-Key").Single());
        using var document = JsonDocument.Parse(json!);
        Assert.Equal("nobody@example.com", document.RootElement.GetProperty("to")[0].GetString());
        Assert.Equal("b@example.com", document.RootElement.GetProperty("reply_to").GetString());
    }
}
