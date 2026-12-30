using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Fff.Platform.Tests;

public sealed class ArchitectureTests(PlatformFixture platform)
{
    /// <summary>Until login exists there is no fallback policy, so an endpoint that forgets to say is caught here.</summary>
    [Fact]
    public async Task Every_endpoint_says_who_may_call_it()
    {
        await using var app = platform.App();
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints;
        Assert.NotEmpty(endpoints);
        Assert.DoesNotContain(endpoints, e => e.Metadata.GetMetadata<IAllowAnonymous>() is null && e.Metadata.GetMetadata<IAuthorizeData>() is null);
    }
}
