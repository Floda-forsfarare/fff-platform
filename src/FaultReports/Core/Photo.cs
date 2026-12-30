namespace Fff.Platform.FaultReports.Core;

public sealed record Photo(long Size, Func<Stream> Open)
{
    /// <summary>The type by the first bytes, never by what the browser says. Null when it is none of ours.</summary>
    public async Task<string?> TypeAsync(CancellationToken cancellationToken)
    {
        var start = new byte[12];
        await using var stream = Open();
        await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken);
        return TypeOf(start);
    }

    public static string? TypeOf(ReadOnlySpan<byte> start) =>
        start.StartsWith<byte>([0xff, 0xd8, 0xff]) ? "image/jpeg"
        : start.StartsWith<byte>([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]) ? "image/png"
        : start.StartsWith("RIFF"u8) && start.Length >= 12 && start[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;
}
