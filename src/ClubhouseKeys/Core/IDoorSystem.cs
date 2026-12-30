namespace Fff.Platform.ClubhouseKeys.Core;

/// <summary>Parakey, which opens the clubhouse door. Throws when it does not do as asked.</summary>
public interface IDoorSystem
{
    /// <summary>The key's id, or null when there is none with its tag.</summary>
    Task<string?> FindAsync(ClubhouseKey key, CancellationToken cancellationToken);

    /// <summary>Not repeatable: always look first. Parakey sends the invitation itself.</summary>
    Task<string> CreateAsync(ClubhouseKey key, CancellationToken cancellationToken);
}
