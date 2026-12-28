namespace Fff.Platform.Accounts.Core;

/// <summary>The latest code mailed to an address. One a time: a new code replaces the last.</summary>
public sealed class LoginCode
{
    public const int MaxAttempts = 5;
    public const int MaxPerHour = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private LoginCode() { }

    /// <summary>Lowercase.</summary>
    public string Address { get; private init; } = "";
    public string ProtectedCode { get; private init; } = "";
    public DateTimeOffset ExpiresAt { get; private init; }
    public int Attempts { get; private init; }
    /// <summary>Codes asked for in the hour that ends at <see cref="HourEndsAt"/>.</summary>
    public int Requests { get; private init; }
    public DateTimeOffset HourEndsAt { get; private init; }
}
