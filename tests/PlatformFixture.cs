using Fff.Platform.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Fff.Platform.Tests.PlatformFixture))]

namespace Fff.Platform.Tests;

/// <summary>One Postgres for the whole run. Every application gets a migrated database of its own.</summary>
public sealed class PlatformFixture : IAsyncLifetime
{
    private const string Template = "platform_template";
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").WithCommand("-c", "max_connections=500").Build();
    private readonly SemaphoreSlim _copying = new(1);

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await ExecuteAsync($"create database {Template}");
        // Unpooled: a database with an open connection cannot be copied.
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(ConnectionTo(Template) + ";Pooling=false").Options);
        await db.Database.MigrateAsync();
    }

    public async Task<TestApp> AppAsync(Action<IWebHostBuilder>? configure = null)
    {
        var name = $"test_{Guid.NewGuid():N}";
        await _copying.WaitAsync();
        try
        {
            await ExecuteAsync($"create database {name} template {Template}");
        }
        finally
        {
            _copying.Release();
        }
        return new TestApp(ConnectionTo(name), configure);
    }

    public async ValueTask DisposeAsync()
    {
        _copying.Dispose();
        await _postgres.DisposeAsync();
    }

    private string ConnectionTo(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database, MaxPoolSize = 10 }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>The application with its outside services faked and its clock in the test's hands.</summary>
public sealed class TestApp(string database, Action<IWebHostBuilder>? configure = null) : WebApplicationFactory<Program>
{
    public const string JobSecret = "a-test-secret-of-at-least-32-characters";
    public const string Site = "https://site.example";

    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development: its settings point at the developer's own database.
        builder.UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:Database", database)
            .UseSetting("ExternalServices:Fake", "true")
            .UseSetting("Site:Origins:0", Site)
            .UseSetting("Site:ApiUrl", "https://api.example")
            .UseSetting("Jobs:Secret", JobSecret)
            .UseSetting("Accounts:LoginAnswerTime", "00:00:00")
            .UseSetting("ClubhouseKeys:AllowedEmails", "everyone")
            .UseSetting("Membership:SignupOpen", "true")
            .UseSetting("Membership:SealingKey", Convert.ToBase64String(new byte[32]))
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
        configure?.Invoke(builder);
    }

    /// <summary>
    /// What the validation at startup finds wrong with a module's settings. Without starting the application: a failed start cleans
    /// up after itself, which can hide the reason on a slow machine.
    /// </summary>
    public static async Task<string> SettingsErrorAsync(Action<WebApplicationBuilder> addModule, params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder();
        foreach (var (key, value) in settings)
            builder.Configuration[key] = value;
        addModule(builder);
        await using var services = builder.Services.BuildServiceProvider();
        var validator = services.GetRequiredService<IAsyncStartupValidator>();
        return (await Assert.ThrowsAnyAsync<Exception>(() => validator.ValidateAsync(TestContext.Current.CancellationToken))).ToString();
    }

    public T Service<T>() where T : notnull => Services.GetRequiredService<T>();

    /// <summary>Work on the database outside the application's own requests.</summary>
    public async Task<T> InDbAsync<T>(Func<PlatformDbContext, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<PlatformDbContext>());
    }

    public async Task<HttpResponseMessage> RunHourlyJobsAsync(string secret = JobSecret, CancellationToken? cancellationToken = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs/hourly");
        request.Headers.Authorization = new("Bearer", secret);
        return await CreateClient().SendAsync(request, cancellationToken ?? TestContext.Current.CancellationToken);
    }
}
