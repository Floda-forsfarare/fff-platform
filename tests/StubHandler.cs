namespace Fff.Platform.Tests;

/// <summary>Answers for an outside service, so that our side of its protocol can be tested.</summary>
public sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
}
