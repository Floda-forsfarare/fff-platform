using System.Security.Cryptography;
using System.Text;

namespace Fff.Platform.ClubhouseKeys.Core;

/// <summary>A key to the clubhouse: one per address and season, however many people share the address.</summary>
public sealed class ClubhouseKey
{
    private const int AlertAfterAttempts = 3;

    private ClubhouseKey() { }

    public Guid Id { get; private init; }
    /// <summary>Lowercase.</summary>
    public string Address { get; private init; } = "";
    public int Season { get; private init; }
    /// <summary>The signup it was first ordered for: what a log can say without the address.</summary>
    public string Reference { get; private init; } = "";
    public DateTimeOffset OrderedAt { get; private init; }
    public int Attempts { get; private init; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    /// <summary>The key's id in Parakey, once it exists there.</summary>
    public string? ParakeyId { get; private set; }
    public DateTimeOffset? AlertedAt { get; private set; }

    /// <summary>
    /// What finds the key in Parakey. The old API made the same tag: another format would give
    /// everyone who has a key a second one.
    /// </summary>
    public string Tag => $"floda-forsfarare-{Season}-m{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Address)))[..12]}";

    public void Exists(string parakeyId) => ParakeyId = parakeyId;

    /// <summary>Once more at once, since most failures are brief, and then with the hourly job.</summary>
    public void TryAgain(DateTimeOffset now) => NextAttemptAt = Attempts < 2 ? now : now.AddMinutes(30);

    /// <summary>True once, when trying again has not helped.</summary>
    public bool ShouldAlert(DateTimeOffset now)
    {
        if (AlertedAt is not null || Attempts < AlertAfterAttempts)
            return false;
        AlertedAt = now;
        return true;
    }

    public override string ToString() => $"{nameof(ClubhouseKey)} {Id}";
}
