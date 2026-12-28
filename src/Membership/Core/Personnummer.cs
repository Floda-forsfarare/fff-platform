using System.Globalization;
using System.Text.RegularExpressions;

namespace Fff.Platform.Membership.Core;

/// <summary>
/// Needed only to register the member in IdrottsArenan. Twelve digits: ten do not say which century.
/// </summary>
public sealed partial record Personnummer
{
    private Personnummer(string digits) => Digits = digits;

    public string Digits { get; }

    public int BirthYear => int.Parse(Digits[..4], CultureInfo.InvariantCulture);

    [GeneratedRegex("^([0-9]{4})([0-9]{2})([0-9]{2})-?([0-9]{4})$")]
    private static partial Regex Shape();

    public static Personnummer? Parse(string? text)
    {
        if (Shape().Match(text?.Trim() ?? "") is not { Success: true } match)
            return null;
        var day = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        // A samordningsnummer has 60 added to the day.
        var date = $"{match.Groups[1]}-{match.Groups[2]}-{(day > 60 ? day - 60 : day):00}";
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var born) || born.Year < 1900)
            return null;
        var digits = string.Concat(match.Groups.Values.Skip(1).Select(group => group.Value));
        return ChecksumIsRight(digits[2..]) ? new(digits) : null;
    }

    public override string ToString() => "[personnummer]";

    /// <summary>Luhn: every other digit doubled, and the digits of the products summed.</summary>
    private static bool ChecksumIsRight(string tenDigits) =>
        tenDigits.Select((digit, i) => (digit - '0') * (i % 2 == 0 ? 2 : 1)).Sum(n => n > 9 ? n - 9 : n) % 10 == 0;
}
