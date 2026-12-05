using System.Text;
using ArcticC.Projects;

namespace ArcticC.Compiler;

/// <summary>Artwork and flight coordinates embedded in an illustrated freestanding boot screen.</summary>
internal sealed record BootArtwork(int MouthX, int MouthY, int StarX, int StarY, byte[] Pixels)
{
    internal const string PayloadFile = "boot-artwork.bin";
    private const int PixelCount = FreestandingVisualLayout.ScreenWidth * FreestandingVisualLayout.ScreenHeight;
    private const int MaxHeaderBytes = 4096;

    internal static BootArtwork Load(string bootLayoutPath, VisualStarFlight flight)
    {
        if (!IsOnScreen(flight.FromX, flight.FromY) || !IsOnScreen(flight.ToX, flight.ToY))
            throw new NativeCompilationException($"{bootLayoutPath}: StarFrom and StarTo must be inside the framebuffer.");

        string path = Path.Combine(Path.GetDirectoryName(bootLayoutPath)!, ProjectWorkspace.BootArtworkFileName);
        using FileStream source = File.OpenRead(path);
        if (source.Length <= PixelCount || source.Length > PixelCount + MaxHeaderBytes)
            throw InvalidArtwork(path);

        int headerLength = (int)source.Length - PixelCount;
        var header = new byte[headerLength];
        source.ReadExactly(header);
        int offset = 0;
        if (ReadToken(header, ref offset) != "P5" ||
            ReadToken(header, ref offset) != FormattableString.Invariant($"{FreestandingVisualLayout.ScreenWidth}") ||
            ReadToken(header, ref offset) != FormattableString.Invariant($"{FreestandingVisualLayout.ScreenHeight}") ||
            ReadToken(header, ref offset) != "255" ||
            !HasRasterSeparator(header.AsSpan(offset)))
            throw InvalidArtwork(path);

        var pixels = new byte[PixelCount];
        source.ReadExactly(pixels);
        return new BootArtwork(flight.FromX, flight.FromY, flight.ToX, flight.ToY, pixels);
    }

    private static bool IsOnScreen(int x, int y) =>
        (uint)x < FreestandingVisualLayout.ScreenWidth && (uint)y < FreestandingVisualLayout.ScreenHeight;

    private static string ReadToken(ReadOnlySpan<byte> header, ref int offset)
    {
        while (offset < header.Length)
        {
            if (IsWhitespace(header[offset]))
                offset++;
            else if (header[offset] == '#')
                while (offset < header.Length && header[offset] is not (10 or 13))
                    offset++;
            else
                break;
        }

        int start = offset;
        while (offset < header.Length && !IsWhitespace(header[offset]) && header[offset] != '#')
            offset++;
        return Encoding.ASCII.GetString(header[start..offset]);
    }

    private static bool IsWhitespace(byte value) => value is 9 or 10 or 11 or 12 or 13 or 32;

    private static bool HasRasterSeparator(ReadOnlySpan<byte> bytes) =>
        bytes is [13, 10] || bytes is [byte only] && IsWhitespace(only);

    private static NativeCompilationException InvalidArtwork(string path) => new(
        $"{path}: Expected a binary grayscale PGM of {FreestandingVisualLayout.ScreenWidth}x{FreestandingVisualLayout.ScreenHeight} pixels with max value 255.");
}
