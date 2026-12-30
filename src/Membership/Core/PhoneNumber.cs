using System.Text.RegularExpressions;

namespace Fff.Platform.Membership.Core;

/// <summary>
/// Kept in one form however it was typed: digits, country code first and no plus, as Swish and the
/// bank report a payer.
/// </summary>
public sealed partial record PhoneNumber
{
    private PhoneNumber(string number) => Number = number;

    public string Number { get; }

    public static PhoneNumber? Parse(string? text) => Format(text ?? "") is var number && Shape().IsMatch(number) ? new(number) : null;

    /// <summary>The one form, or the text as typed when it is not a number we know.</summary>
    public static string Format(string text)
    {
        var typed = text.Trim();
        // "+46 (0)70": the zero is dropped only right after the country code.
        var compact = Separators().Replace(ZeroInBrackets().Replace(typed, "$1"), "");
        if (Swedish().Match(compact) is { Success: true } swedish)
            return $"46{swedish.Groups[1]}{swedish.Groups[2]}{swedish.Groups[3]}";
        return Foreign().Match(compact) is { Success: true } foreign ? foreign.Groups[1].Value : typed;
    }

    public override string ToString() => "[phone]";

    [GeneratedRegex(@"^\+?[0-9][0-9 -]{5,18}$")]
    private static partial Regex Shape();

    [GeneratedRegex(@"^((?:\+|00)\s*[0-9]{1,3})[\s\-.\u2010-\u2015]*\(0\)")]
    private static partial Regex ZeroInBrackets();

    [GeneratedRegex(@"[\s\-().\u2010-\u2015]")]
    private static partial Regex Separators();

    // Without + or 00, 46 is the country code only in front of a mobile number.
    [GeneratedRegex("^(?:(?:\\+|00)460?([1-9][0-9]{6,10})|460?(7[0-9]{8})|0([1-9][0-9]{5,10}))$")]
    private static partial Regex Swedish();

    [GeneratedRegex(@"^(?:\+|00)([1-9][0-9]{6,14})$")]
    private static partial Regex Foreign();
}
