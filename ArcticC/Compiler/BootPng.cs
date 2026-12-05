using System.Buffers.Binary;
using System.IO.Compression;

namespace ArcticC.Compiler;

/// <summary>A boot PNG decoded into top-down, unpremultiplied RGBA pixels.</summary>
internal sealed record BootPng(int Width, int Height, byte[] Pixels)
{
    private const int MaximumFileBytes = 32 * 1024 * 1024;
    private const int MaximumDimension = 4096;
    private const uint HeaderChunk = 0x49484452; // IHDR
    private const uint PaletteChunk = 0x504C5445; // PLTE
    private const uint TransparencyChunk = 0x74524E53; // tRNS
    private const uint DataChunk = 0x49444154; // IDAT
    private const uint EndChunk = 0x49454E44; // IEND
    private static readonly uint[] CrcTable = CreateCrcTable();
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    internal static BootPng Load(string path) => Load(path, MaximumFileBytes, MaximumDimension, out _);

    internal static BootPng Load(string path, int maximumFileBytes, int maximumDimension, out byte[] encoded)
    {
        try
        {
            using FileStream source = File.OpenRead(path);
            if (source.Length > maximumFileBytes)
                throw Invalid(path, $"The PNG file exceeds the {maximumFileBytes}-byte input limit.");

            encoded = new byte[(int)source.Length];
            source.ReadExactly(encoded);
            if (source.ReadByte() != -1)
                throw Invalid(path, "The PNG file changed while it was being read.");

            return Decode(path, encoded, maximumDimension);
        }
        catch (EndOfStreamException)
        {
            throw Invalid(path, "The PNG image data is truncated.");
        }
        catch (InvalidDataException)
        {
            throw Invalid(path, "The PNG contains invalid compressed image data.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Invalid(path, $"Could not read the PNG file. {exception.Message}");
        }
    }

    internal static BootPng Decode(string path, ReadOnlySpan<byte> encoded, int maximumDimension)
    {
        if (!encoded.StartsWith(Signature))
            throw Invalid(path, "Expected a PNG image.");

        using var compressed = new MemoryStream();
        PngFormat format = default;
        ReadOnlySpan<byte> palette = default;
        ReadOnlySpan<byte> transparency = default;
        bool seenHeader = false;
        bool seenData = false;
        bool endedData = false;
        int offset = Signature.Length;
        while (encoded.Length - offset >= 12)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(encoded[offset..]);
            if (length > encoded.Length - offset - 12)
                throw Invalid(path, "A PNG chunk extends beyond the end of the file.");

            ReadOnlySpan<byte> chunk = encoded.Slice(offset + 4, (int)length + 4);
            ReadOnlySpan<byte> data = chunk[4..];
            uint type = BinaryPrimitives.ReadUInt32BigEndian(chunk);
            offset += chunk.Length + 4;
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(encoded[offset..]);
            offset += 4;
            if (ComputeCrc(chunk) != crc)
                throw Invalid(path, "A PNG chunk has an invalid checksum.");

            if (!seenHeader && type != HeaderChunk)
                throw Invalid(path, "The PNG must begin with its image header.");
            if (seenData && type != DataChunk)
                endedData = true;

            switch (type)
            {
                case HeaderChunk:
                    if (seenHeader)
                        throw Invalid(path, "The PNG contains more than one image header.");
                    format = ReadFormat(path, data, maximumDimension);
                    seenHeader = true;
                    break;
                case PaletteChunk:
                    if (seenData || !palette.IsEmpty || !transparency.IsEmpty || format.ColorType is 0 or 4 ||
                        data.Length is < 3 or > 768 || data.Length % 3 != 0 ||
                        (format.ColorType == 3 && data.Length / 3 > 1 << format.BitDepth))
                        throw Invalid(path, "The PNG palette is invalid or out of order.");
                    palette = data;
                    break;
                case TransparencyChunk:
                    if (seenData || !transparency.IsEmpty || !ValidTransparency(format, palette, data))
                        throw Invalid(path, "The PNG transparency information is invalid or out of order.");
                    transparency = data;
                    break;
                case DataChunk:
                    if (endedData || (format.ColorType == 3 && palette.IsEmpty))
                        throw Invalid(path, "The PNG image data is out of order or has no palette.");
                    compressed.Write(data);
                    seenData = true;
                    break;
                case EndChunk:
                    if (!data.IsEmpty || compressed.Length < 6 || offset != encoded.Length)
                        throw Invalid(path, "The PNG image data or end marker is invalid.");
                    return InflateRows(path, format, compressed, palette, transparency);
                default:
                    if ((chunk[0] & 0x20) == 0)
                        throw Invalid(path, "The PNG contains an unsupported critical chunk.");
                    break;
            }
        }

        throw Invalid(path, "The PNG end marker is missing.");
    }

    private static PngFormat ReadFormat(string path, ReadOnlySpan<byte> data, int maximumDimension)
    {
        if (data.Length != 13)
            throw Invalid(path, "The PNG image header is invalid.");

        uint width = BinaryPrimitives.ReadUInt32BigEndian(data);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
        if (width == 0 || width > maximumDimension || height == 0 || height > maximumDimension)
            throw Invalid(path, $"PNG dimensions must be from 1 to {maximumDimension} pixels per side.");
        if (data[10] != 0 || data[11] != 0 || data[12] != 0)
            throw Invalid(path, "Save the image as a non-interlaced PNG with standard compression and filters.");

        int depth = data[8];
        int colorType = data[9];
        int channels = colorType switch
        {
            0 or 3 when depth is 1 or 2 or 4 or 8 => 1,
            2 when depth == 8 => 3,
            4 when depth == 8 => 2,
            6 when depth == 8 => 4,
            _ => throw Invalid(path, "Use an 8-bit RGB, RGBA or grayscale PNG, or an indexed PNG."),
        };
        return new((int)width, (int)height, colorType, depth, channels);
    }

    private static bool ValidTransparency(PngFormat format, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency) =>
        format.ColorType switch
        {
            0 => transparency.Length == 2 && BinaryPrimitives.ReadUInt16BigEndian(transparency) < 1 << format.BitDepth,
            2 => transparency is [0, _, 0, _, 0, _],
            3 => transparency.Length > 0 && transparency.Length <= palette.Length / 3,
            _ => false,
        };

    private static BootPng InflateRows(string path, PngFormat format, MemoryStream compressed,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        compressed.Position = 0;
        using var inflate = new ZLibStream(compressed, CompressionMode.Decompress);
        int bitsPerPixel = format.BitDepth * format.Channels;
        int filterStride = (bitsPerPixel + 7) / 8;
        int rowBytes = (format.Width * bitsPerPixel + 7) / 8;
        int rgbaStride = format.Width * 4;
        var pixels = new byte[rgbaStride * format.Height];
        var current = new byte[rowBytes];
        var previous = new byte[rowBytes];
        for (int y = 0; y < format.Height; y++)
        {
            int filter = inflate.ReadByte();
            if (filter < 0)
                throw new EndOfStreamException();
            if (filter > 4)
                throw Invalid(path, "The PNG contains an invalid row filter.");

            inflate.ReadExactly(current);
            UndoFilter(current, previous, filter, filterStride);
            ConvertRow(path, current, pixels.AsSpan(y * rgbaStride, rgbaStride), format, palette, transparency);
            (previous, current) = (current, previous);
        }

        if (inflate.ReadByte() != -1)
            throw Invalid(path, "The PNG contains more pixels than its header specifies.");

        return new(format.Width, format.Height, pixels);
    }

    private static void UndoFilter(Span<byte> row, ReadOnlySpan<byte> previous, int filter, int stride)
    {
        if (filter == 0)
            return;

        for (int index = 0; index < row.Length; index++)
        {
            int left = index >= stride ? row[index - stride] : 0;
            int above = previous[index];
            int corner = index >= stride ? previous[index - stride] : 0;
            int predictor = filter switch
            {
                1 => left,
                2 => above,
                3 => (left + above) / 2,
                _ => Paeth(left, above, corner),
            };
            row[index] = unchecked((byte)(row[index] + predictor));
        }
    }

    private static int Paeth(int left, int above, int corner)
    {
        int prediction = left + above - corner;
        int leftError = Math.Abs(prediction - left);
        int aboveError = Math.Abs(prediction - above);
        int cornerError = Math.Abs(prediction - corner);
        if (leftError <= aboveError && leftError <= cornerError)
            return left;
        return aboveError <= cornerError ? above : corner;
    }

    private static void ConvertRow(string path, ReadOnlySpan<byte> row, Span<byte> rgba, PngFormat format,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        int mask = (1 << format.BitDepth) - 1;
        for (int x = 0; x < format.Width; x++)
        {
            Span<byte> pixel = rgba.Slice(x * 4, 4);
            int sample = x * format.Channels;
            switch (format.ColorType)
            {
                case 0:
                    int gray = ReadSample(row, x, format.BitDepth, mask);
                    pixel[0] = pixel[1] = pixel[2] = (byte)(gray * byte.MaxValue / mask);
                    pixel[3] = !transparency.IsEmpty && gray == BinaryPrimitives.ReadUInt16BigEndian(transparency)
                        ? (byte)0 : byte.MaxValue;
                    break;
                case 2:
                    row.Slice(sample, 3).CopyTo(pixel);
                    bool invisible = !transparency.IsEmpty && pixel[0] == transparency[1] &&
                        pixel[1] == transparency[3] && pixel[2] == transparency[5];
                    pixel[3] = invisible ? (byte)0 : byte.MaxValue;
                    break;
                case 3:
                    int index = ReadSample(row, x, format.BitDepth, mask);
                    if (index >= palette.Length / 3)
                        throw Invalid(path, "A PNG pixel refers to a missing palette entry.");
                    palette.Slice(index * 3, 3).CopyTo(pixel);
                    pixel[3] = index < transparency.Length ? transparency[index] : byte.MaxValue;
                    break;
                case 4:
                    pixel[0] = pixel[1] = pixel[2] = row[sample];
                    pixel[3] = row[sample + 1];
                    break;
                case 6:
                    row.Slice(sample, 4).CopyTo(pixel);
                    break;
            }
        }
    }

    private static int ReadSample(ReadOnlySpan<byte> row, int x, int depth, int mask)
    {
        int offset = x * depth;
        return (row[offset / 8] >> (8 - depth - offset % 8)) & mask;
    }

    private static uint ComputeCrc(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in data)
            crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
        return ~crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
            table[index] = crc;
        }
        return table;
    }

    private static NativeCompilationException Invalid(string path, string message) => new($"{path}: {message}");

    private readonly record struct PngFormat(int Width, int Height, int ColorType, int BitDepth, int Channels);
}
