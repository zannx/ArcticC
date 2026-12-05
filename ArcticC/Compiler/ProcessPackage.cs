using System.Buffers.Binary;
using System.Text;

namespace ArcticC.Compiler;

internal sealed record ProcessPackageMetadata(string Name, string Version, byte Icon)
{
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static byte ParseIcon(string value) => value switch
    {
        "app" => 0,
        "counter" => 1,
        "tool" => 2,
        "document" => 3,
        _ => throw new ArgumentException("Use app, counter, tool or document for the application icon."),
    };

    internal byte[] Encode()
    {
        int nameBytes = StrictUtf8.GetByteCount(Name);
        if (nameBytes is < 1 or > 48 || string.IsNullOrWhiteSpace(Name) || Name.Any(char.IsControl))
            throw new ArgumentException("The application name must contain 1 to 48 printable UTF-8 bytes.");
        if (Version.Length is < 1 or > 24 || !Version.All(IsVersionCharacter))
            throw new ArgumentException("The version must contain 1 to 24 letters, digits or ._+- characters.");
        if (Icon > 15)
            throw new ArgumentException("Invalid application icon.");
        var metadata = new byte[4 + nameBytes + Version.Length];
        metadata[0] = (byte)nameBytes;
        metadata[1] = (byte)Version.Length;
        metadata[2] = Icon;
        StrictUtf8.GetBytes(Name, metadata.AsSpan(4, nameBytes));
        Encoding.ASCII.GetBytes(Version, metadata.AsSpan(4 + nameBytes));
        return metadata;
    }

    internal static bool IsVersionCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '+' or '-';
}

internal enum PackageInstallResult : byte
{
    Installed, InvalidRequest, InvalidPackage, StorageUnavailable, WriteFailed,
}

internal static class ProcessPackage
{
    internal const string Extension = ".acapp";
    internal const int MaximumCodeBytes = 4096;
    private const int HeaderBytes = 24;
    private const int MaximumPackageBytes = HeaderBytes + MaximumCodeBytes;
    private const uint LegacyVersion = 1;
    private const uint MetadataVersion = 2;
    private const int MaximumTransferChunk = 180;
    private static ReadOnlySpan<byte> Magic => "ACAPP\0\0\0"u8;

    internal static byte[] Create(ReadOnlySpan<byte> code, ProcessPackageMetadata? metadata = null)
    {
        if (code.Length is < 1 or > MaximumCodeBytes)
            throw new NativeCompilationException("The compiled application must fit in one 4096-byte program page.");

        byte[] trailer = metadata?.Encode() ?? [];
        if (code.Length + trailer.Length > MaximumCodeBytes)
            throw new NativeCompilationException("The application and its metadata must fit in the 4120-byte package limit.");
        var data = new byte[HeaderBytes + code.Length + trailer.Length];
        Magic.CopyTo(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), trailer.Length == 0 ? LegacyVersion : MetadataVersion);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), code.Length);
        // The user emitter starts execution at the beginning of the code image.
        code.CopyTo(data.AsSpan(HeaderBytes));
        trailer.CopyTo(data.AsSpan(HeaderBytes + code.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(20), ComputeChecksum(data.AsSpan(HeaderBytes)));
        return data;
    }

    internal static byte[] Read(string path)
    {
        using FileStream file = File.OpenRead(path);
        if (file.Length is <= HeaderBytes or > MaximumPackageBytes)
            throw InvalidPackage();
        var data = new byte[(int)file.Length];
        file.ReadExactly(data);
        Validate(data);
        return data;
    }

    private static void Validate(ReadOnlySpan<byte> data)
    {
        if (data.Length is <= HeaderBytes or > MaximumPackageBytes || !data.StartsWith(Magic))
            throw InvalidPackage();
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        int codeLength = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        if (codeLength < 1 || codeLength > data.Length - HeaderBytes ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[16..]) >= codeLength ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[20..]) != ComputeChecksum(data[HeaderBytes..]))
            throw InvalidPackage();
        ReadOnlySpan<byte> metadata = data[(HeaderBytes + codeLength)..];
        if (version == LegacyVersion && metadata.IsEmpty)
            return;
        if (version != MetadataVersion || metadata.Length < 4)
            throw InvalidPackage();
        int nameLength = metadata[0];
        int versionLength = metadata[1];
        if (nameLength is < 1 or > 48 || versionLength is < 1 or > 24 || metadata[2] > 15 || metadata[3] != 0 ||
            metadata.Length != 4 + nameLength + versionLength)
            throw InvalidPackage();
        try
        {
            string name = ProcessPackageMetadata.StrictUtf8.GetString(metadata.Slice(4, nameLength));
            if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
                throw InvalidPackage();
        }
        catch (DecoderFallbackException) { throw InvalidPackage(); }
        foreach (byte value in metadata[(4 + nameLength)..])
            if (!ProcessPackageMetadata.IsVersionCharacter((char)value))
                throw InvalidPackage();
    }

    internal static void WriteTransferScript(TextWriter output, string packagePath, string guestPath)
    {
        string destination = guestPath.Replace('/', '\\');
        string[] components = destination.Length >= 4 ? destination[3..].Split('\\') : [];
        if (!destination.StartsWith("C:\\", StringComparison.OrdinalIgnoreCase) ||
            !destination.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ||
            Encoding.UTF8.GetByteCount(destination) > 66 ||
            components.Any(part => part.Length == 0 || part is "." or ".." ||
                part.Any(character => char.IsControl(character) || character is ':' or '"' or '|' or '<' or '>' or '%' or '&')))
            throw new ArgumentException("Specify an absolute guest path on C: ending in .acapp.", nameof(guestPath));

        byte[] package = Read(packagePath);
        output.WriteLine(FormattableString.Invariant($"proc install \"{destination}\" {package.Length}"));
        for (int offset = 0; offset < package.Length; offset += MaximumTransferChunk)
        {
            int count = Math.Min(MaximumTransferChunk, package.Length - offset);
            output.WriteLine("proc data " + Convert.ToHexString(package.AsSpan(offset, count)));
        }
        output.WriteLine("proc commit");
    }

    internal static async Task SendAsync(Stream serial, byte[] package, CancellationToken cancellationToken)
    {
        Validate(package);
        var frame = new byte[sizeof(int) + package.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, package.Length);
        package.CopyTo(frame, sizeof(int));
        await serial.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await serial.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static bool IsInstallId(string id) => id.Length is >= 1 and <= 32 && IsIdLetterOrDigit(id[0]) &&
        id.All(character => IsIdLetterOrDigit(character) || character is '_' or '-');

    private static bool IsIdLetterOrDigit(char character) => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character);

    internal static async Task<PackageInstallResult> InstallAsync(Stream channel, string id, byte[] package,
        CancellationToken cancellationToken)
    {
        Validate(package);
        if (!IsInstallId(id))
            throw new ArgumentException("Use a 1 to 32-character ID with lowercase ASCII letters, digits, hyphens or underscores.", nameof(id));
        const int headerLength = 9;
        byte[] frame = new byte[headerLength + id.Length + package.Length];
        "ACIN"u8.CopyTo(frame);
        frame[4] = (byte)id.Length;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(5), package.Length);
        Encoding.ASCII.GetBytes(id, frame.AsSpan(headerLength));
        package.CopyTo(frame, headerLength + id.Length);
        await channel.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await channel.FlushAsync(cancellationToken).ConfigureAwait(false);
        var reply = new byte[1];
        await channel.ReadExactlyAsync(reply, cancellationToken).ConfigureAwait(false);
        if (reply[0] > (byte)PackageInstallResult.WriteFailed)
            throw new IOException("QEMU sent an unexpected application installation response.");
        return (PackageInstallResult)reply[0];
    }

    private static uint ComputeChecksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        return ~crc;
    }

    private static NativeCompilationException InvalidPackage() =>
        new("Invalid ArcticC application package header, size, entry point or checksum.");
}
