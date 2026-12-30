using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Fff.Platform.Tests;

public sealed partial class ArchitectureTests(PlatformFixture platform)
{
    /// <summary>Everything else needs a login. A new open endpoint is added here, where a reviewer sees it.</summary>
    [Fact]
    public async Task Only_these_endpoints_are_open_to_anyone()
    {
        await using var app = await platform.AppAsync();
        var open = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => $"{string.Join(',', e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])} {e.RoutePattern.RawText}");
        Assert.Equal(
        [
            "GET /api/g/floda-forsfarare/offer",
            "GET /api/login/google",
            "GET /api/reports",
            "GET /api/reports/photos/{key:guid}",
            "GET /health",
            "GET /openapi/{documentName}.json",
            "POST /api/g/floda-forsfarare/quote",
            "POST /api/jobs/hourly",
            "POST /api/login",
            "POST /api/login/code",
            "POST /api/login/password",
            "POST /api/logout",
            "POST /api/reports",
            "POST /api/signup",
            "POST /api/stripe/webhook",
        ], open.Select(name => name.TrimEnd('/')).Order(StringComparer.Ordinal));
    }

    /// <summary>The server's own limit is 30 MB, which anyone could then make it hold in memory.</summary>
    [Fact]
    public async Task Every_endpoint_that_reads_a_body_limits_its_size()
    {
        await using var app = await platform.AppAsync();
        var unlimited = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") == true && e.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is null)
            .Select(e => e.RoutePattern.RawText);
        // These read no body.
        Assert.Equal(["/api/jobs/hourly", "/api/logout"], unlimited.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Slices_keep_to_their_boundaries()
    {
        var source = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "src");
        string[] slices = [.. Directory.GetDirectories(source).Select(d => Path.GetFileName(d)!).Where(name => name is not ("Shared" or "Migrations" or "bin" or "obj" or "Properties"))];
        Assert.NotEmpty(slices);

        var broken = from file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                     let path = Path.GetRelativePath(source, file).Replace('\\', '/').Split('/')
                     where path is [not ("bin" or "obj" or "Migrations"), _, ..]
                     from Match use in Uses().Matches(File.ReadAllText(file))
                     where !IsAllowed(path[0], path.Length > 2 ? path[1] : "", use.Value, slices)
                     select $"{string.Join('/', path)} uses {use.Value}";
        Assert.Empty(broken);
    }

    [Theory]
    [InlineData("FaultReports", "Core", "Mail.Core", true)]
    [InlineData("FaultReports", "Core", "Mail.Infrastructure", false)]
    [InlineData("FaultReports", "Core", "FaultReports.Infrastructure", false)]
    [InlineData("FaultReports", "Core", "Microsoft.AspNetCore", false)]
    [InlineData("FaultReports", "Core", "Microsoft.AspNetCore.Http", false)]
    [InlineData("FaultReports", "Endpoints", "FaultReports.Infrastructure", false)]
    [InlineData("FaultReports", "Infrastructure", "Amazon.S3", true)]
    [InlineData("Shared", "", "Mail.Core", false)]
    public void The_boundary_check_itself_works(string slice, string layer, string use, bool allowed) =>
        Assert.Equal(allowed, IsAllowed(slice, layer, use, ["FaultReports", "Mail"]));

    private static bool IsAllowed(string slice, string layer, string use, string[] slices)
    {
        var (root, part) = (use.Split('.')[0], use.Split('.')[1]);
        if (slices.Contains(root))
            return root == slice
                // Endpoints -> Core <- Infrastructure; the module wires all three together.
                ? layer is "" || part is "Core" || part == layer
                : slice != "Shared" && part == "Core";
        return layer != "Core";
    }

    /// <summary>A slice's layer, however it is named, or what Core may not know: HTTP and vendors. Identity and DataProtection are
    /// neither, only named as if they were.</summary>
    [GeneratedRegex(@"\b(?:[A-Z]\w+\.(?:Core|Endpoints|Infrastructure)\b|Microsoft\.AspNetCore(?!\.(?:Identity|DataProtection)\b)|System\.Net\.Http\b|Amazon\.\w+|Google\.\w+|Stripe\.\w+)")]
    private static partial Regex Uses();

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
