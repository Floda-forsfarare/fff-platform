using System.Collections;
using System.Text.RegularExpressions;

namespace Fff.Platform.Shared;

/// <summary>
/// The net under the rule that telemetry holds no personal data: an error message from an outside
/// service can quote back what it was sent.
/// </summary>
public static partial class Masking
{
    // Ten or twelve digits with an optional separator. An id that happens to have this shape is
    // masked too; losing that is the cheaper mistake.
    [GeneratedRegex(@"(?<![0-9])[0-9]{6}(?:[0-9]{2})?[-+]?[0-9]{4}(?![0-9])")]
    private static partial Regex Personnummer();

    // The lengths are bounded so that a long run without an address stays cheap.
    [GeneratedRegex(@"[^\s@""'<>,;:()/?&=]{1,64}(?:@|%40)[^\s@""'<>,;:()/?&=]{1,255}\.[^\s@""'<>,;:()/?&=.]{2,63}", RegexOptions.IgnoreCase)]
    private static partial Regex Email();

    public static string Mask(string text) => Email().Replace(Personnummer().Replace(text, "[personnummer]"), "[email]");

    /// <summary>Numbers and booleans pass; anything else is exported as its masked text.</summary>
    public static object? MaskValue(object? value) => value switch
    {
        null or bool or int or long or double or float or short or byte => value,
        IEnumerable items and not string => Mask(string.Join(", ", items.Cast<object?>())),
        _ => Mask(value.ToString() ?? ""),
    };
}
