namespace Fff.Platform.Shared;

/// <summary>Servers run in UTC, where the first hours of a Swedish day belong to the day before.</summary>
public static class SwedishTime
{
    private static readonly TimeZoneInfo Stockholm = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    public static DateTime Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Stockholm).DateTime;

    public static DateOnly Date(DateTimeOffset instant) => DateOnly.FromDateTime(Local(instant));
}
