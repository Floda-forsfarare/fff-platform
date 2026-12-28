namespace Fff.Platform.Shared;

/// <summary>What an operation came to: a value, or an expected failure. Faults are exceptions.</summary>
public union Result<T>(T, Failure) where T : notnull;

public enum FailureKind
{
    Invalid,
    NotSignedIn,
    Refused,
    NotFound,
    Conflict,
    TooMany,
    Unavailable,
}

/// <param name="Code">Stable, for programs.</param>
/// <param name="Messages">Swedish, to show the visitor.</param>
public sealed record Failure(FailureKind Kind, string Code, params IReadOnlyList<string> Messages);
