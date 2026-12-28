using System.Collections.Concurrent;

namespace Fff.Platform.Mail.Core;

/// <summary>
/// Sending that goes on after the answer. A shutdown waits for it: the web server stops first, so
/// nothing is added by then. Only for mail that would tell something by the time it takes.
/// </summary>
public sealed class UnfinishedMail : IHostedService
{
    private readonly ConcurrentDictionary<Task, byte> _sending = [];

    /// <param name="sending">Must have a deadline of its own, and never throw.</param>
    public void Add(Task sending)
    {
        _sending.TryAdd(sending, 0);
        _ = sending.ContinueWith(done => _sending.TryRemove(done, out _), TaskScheduler.Default);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.WhenAll(_sending.Keys).WaitAsync(cancellationToken);
}
