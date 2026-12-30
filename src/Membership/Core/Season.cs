using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

/// <summary>A calendar year of membership.</summary>
public readonly record struct Season(int Year)
{
    /// <summary>The next one from 1 December: who joins in December gets the rest of the month free.</summary>
    public static Season OnSale(DateTimeOffset now) => SwedishTime.Date(now) is { Month: 12 } today ? new(today.Year + 1) : new(SwedishTime.Date(now).Year);

    /// <summary>The age turned during the season, never the exact birthday.</summary>
    public int AgeOf(int birthYear) => Year - birthYear;

    /// <summary>Needs a guardian, and may share the key of whoever signed up.</summary>
    public bool IsMinor(int birthYear) => AgeOf(birthYear) < 18;

    public override string ToString() => $"{Year}";
}
