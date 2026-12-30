using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Fff.Platform.Tests.PlatformFixture))]

namespace Fff.Platform.Tests;

/// <summary>One Postgres for the whole run, and the application in front of it.</summary>
public sealed class PlatformFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    public WebApplicationFactory<Program> App(Action<IWebHostBuilder>? configure = null) => App(_postgres.GetConnectionString(), configure);

    public static WebApplicationFactory<Program> App(string database, Action<IWebHostBuilder>? configure = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            // Not Development: its settings point at the developer's own database.
            host.UseEnvironment("Testing").UseSetting("ConnectionStrings:Database", database);
            configure?.Invoke(host);
        });

    public ValueTask DisposeAsync() => _postgres.DisposeAsync();
}
