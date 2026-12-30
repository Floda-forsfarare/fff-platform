using System.Text.RegularExpressions;

namespace Fff.Platform.Shared;

/// <summary>An email address as typed, trimmed. Prints as a mask, so it cannot slip into a log.</summary>
public sealed partial record Email
{
    public const string Pattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";

    public const int MaxLength = 254;

    [GeneratedRegex(Pattern)]
    private static partial Regex Shape();

    private Email(string address) => Address = address;

    public string Address { get; }

    public static Email? Parse(string? text) =>
        text?.Trim() is { Length: > 0 and <= MaxLength } address && Shape().IsMatch(address) && !address.Any(char.IsControl) ? new Email(address) : null;

    public override string ToString() => "[email]";
}
