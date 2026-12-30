using System.Collections.Concurrent;
using Fff.Platform.ClubhouseKeys.Core;

namespace Fff.Platform.ClubhouseKeys.Infrastructure;

/// <summary>Parakey in memory, for local runs and tests.</summary>
public sealed class FakeDoorSystem : IDoorSystem
{
    public ConcurrentQueue<(string Address, string Tag)> Keys { get; } = [];
    /// <summary>How many calls from now on fail.</summary>
    public int Failures { get; set; }
    /// <summary>A key is created, but the answer is lost.</summary>
    public bool LosesAnswers { get; set; }

    public Task<string?> FindAsync(ClubhouseKey key, CancellationToken cancellationToken)
    {
        if (Failures > 0)
        {
            Failures--;
            throw new HttpRequestException("Parakey does not answer");
        }
        return Task.FromResult(Keys.Any(existing => existing.Tag == key.Tag) ? $"id-{key.Tag}" : null);
    }

    public Task<string> CreateAsync(ClubhouseKey key, CancellationToken cancellationToken)
    {
        Keys.Enqueue((key.Address, key.Tag));
        return LosesAnswers ? throw new HttpRequestException("The answer was lost") : Task.FromResult($"id-{key.Tag}");
    }
}
