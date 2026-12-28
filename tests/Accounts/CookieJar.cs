using System.Collections.Concurrent;

namespace Fff.Platform.Tests.Accounts;

/// <summary>
/// Keeps cookies as a browser does, but never lets one expire by itself: .NET's own jar reads the real
/// clock, while the server sets the times by the test's. What has expired is the server's to refuse.
/// </summary>
internal sealed class CookieJar : DelegatingHandler
{
    private readonly ConcurrentDictionary<string, string> _cookies = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!_cookies.IsEmpty)
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
        var response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            foreach (var cookie in cookies)
            {
                var (name, value) = cookie.Split(';')[0].Split('=', 2) is [var n, var v] ? (n, v) : throw new InvalidOperationException("Not a cookie");
                // The server deletes one by emptying it.
                if (value.Length == 0)
                    _cookies.TryRemove(name, out _);
                else
                    _cookies[name] = value;
            }
        return response;
    }
}
