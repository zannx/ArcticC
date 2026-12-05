using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ArcticC.Projects;

internal enum FreestandingDiskEntryKind : byte
{
    Directory = 1,
    TextFile = 2,
    Link = 3,
    BinaryFile = 4,
}

internal sealed record FreestandingDiskCatalogEntry(string Path, FreestandingDiskEntryKind Kind, int ByteLength,
    bool IsCompressed, string? LinkTarget, int Slot, bool IsReadOnly);

internal sealed class FreestandingDiskCatalog
{
    // On-disk fields from FreestandingAta.s and FreestandingFileSystem.s.
    private const int SectorSize = 512;
    private const int CatalogSlots = 64;
    private const int BinaryBankSectors = 9;
    private const int PathOffset = 16;
    private const int MaximumPathBytes = 64;
    private const int PayloadOffset = PathOffset + MaximumPathBytes;
    private const int MaximumTextBytes = SectorSize - PayloadOffset;
    private const int MaximumBinaryBytes = 4120;
    private const int RecordChecksumOffset = 12;
    private const byte ReadOnlyAttribute = 0x01;
    private const byte SupportedAttributes = ReadOnlyAttribute | 0x20;
    private const byte DenyWritePolicy = 0x01;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly Dictionary<string, byte[]> files;

    private FreestandingDiskCatalog(uint version, string sha256, List<FreestandingDiskCatalogEntry> entries,
        Dictionary<string, byte[]> files)
    {
        Version = version;
        Sha256 = sha256;
        Entries = entries.AsReadOnly();
        this.files = files;
    }

    internal uint Version { get; }
    internal string Sha256 { get; }
    internal IReadOnlyList<FreestandingDiskCatalogEntry> Entries { get; }

    internal byte[] ReadFile(string path)
    {
        if (!files.TryGetValue(path, out byte[]? data))
            throw new InvalidOperationException("Select a regular ArcticFS file to export.");
        return data.ToArray();
    }

    internal static FreestandingDiskCatalog Parse(ReadOnlySpan<byte> snapshot)
    {
        if (snapshot.Length != FreestandingDiskImage.ImageSize)
            throw new InvalidDataException($"An ArcticFS snapshot must be exactly {FreestandingDiskImage.ImageSize} bytes.");

        // All metadata, exports and the fingerprint describe the same immutable bytes.
        byte[] image = snapshot.ToArray();
        if (!image.AsSpan().StartsWith("ARCTICFS"u8))
            throw new InvalidDataException("This snapshot does not contain an ArcticFS volume.");
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(8));
        if (version is not (1 or 2))
            throw new InvalidDataException($"ArcticFS version {version} is unsupported. Expected version 1 or 2.");

        var records = new Dictionary<string, FreestandingDiskCatalogEntry>(StringComparer.Ordinal);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (int slot = 1; slot <= CatalogSlots; slot++)
        {
            ReadOnlySpan<byte> record = image.AsSpan(slot * SectorSize, SectorSize);
            if (version == 2 && ComputeCrc32(record, zeroRecordChecksum: true) !=
                BinaryPrimitives.ReadUInt32LittleEndian(record[RecordChecksumOffset..]))
                throw InvalidSlot(slot, "catalog checksum mismatch.");
            if (record[0] == 0)
                continue;

            var kind = (FreestandingDiskEntryKind)record[0];
            string path = ReadPath(slot, record, PathOffset, record[1], "entry path");
            int length = BinaryPrimitives.ReadUInt16LittleEndian(record[2..]);
            bool readOnly = false;
            bool compressed = false;
            string? link = null;
            byte[]? content = null;
            switch (kind)
            {
                case FreestandingDiskEntryKind.Directory:
                    if (length != 0 || record[4] != 0 || record[5] != 0)
                        throw InvalidSlot(slot, "directory records cannot contain file data or attributes.");
                    break;
                case FreestandingDiskEntryKind.Link:
                    if (version != 2 || record[4..12].IndexOfAnyExcept((byte)0) >= 0)
                        throw InvalidSlot(slot, "invalid symbolic link metadata.");
                    link = ReadPath(slot, record, PayloadOffset, length, "link target");
                    break;
                case FreestandingDiskEntryKind.TextFile:
                    readOnly = ReadFilePolicy(slot, record);
                    content = ReadText(slot, version, record, length, out compressed);
                    break;
                case FreestandingDiskEntryKind.BinaryFile:
                    readOnly = ReadFilePolicy(slot, record);
                    content = ReadBinary(slot, version, record, image, length);
                    break;
                default:
                    throw InvalidSlot(slot, $"unknown record type {record[0]}.");
            }

            if (!records.TryAdd(path, new(path, kind, content?.Length ?? 0, compressed, link, slot, readOnly)))
                throw InvalidSlot(slot, $"duplicate path '{path}'.");
            if (content is not null)
                files.Add(path, content);
        }

        foreach (FreestandingDiskCatalogEntry entry in records.Values)
        {
            int separator = entry.Path.LastIndexOf('/');
            if (separator > 0 && (!records.TryGetValue(entry.Path[..separator], out FreestandingDiskCatalogEntry? parent) ||
                parent.Kind != FreestandingDiskEntryKind.Directory))
                throw InvalidSlot(entry.Slot, $"'{entry.Path}' is missing its parent directory.");
        }

        return new(version, Convert.ToHexString(SHA256.HashData(image)),
            [.. records.Values.OrderBy(entry => entry.Path, StringComparer.Ordinal)], files);
    }

    private static string ReadPath(int slot, ReadOnlySpan<byte> record, int offset, int length, string field)
    {
        if (length is < 2 or > MaximumPathBytes)
            throw InvalidSlot(slot, $"invalid {field} length.");
        string path = DecodeUtf8(slot, record.Slice(offset, length), field);
        if (path[0] != '/' || path.Any(character => character < ' ' || character is '\u007f' or '\\') ||
            path[1..].Split('/').Any(piece => piece is "" or "." or ".."))
            throw InvalidSlot(slot, $"invalid canonical {field}.");
        return path;
    }

    private static bool ReadFilePolicy(int slot, ReadOnlySpan<byte> record)
    {
        if ((record[4] & ~SupportedAttributes) != 0 || (record[5] & ~DenyWritePolicy) != 0)
            throw InvalidSlot(slot, "unsupported file attributes or access policy.");
        return (record[4] & ReadOnlyAttribute) != 0 || (record[5] & DenyWritePolicy) != 0;
    }

    private static byte[] ReadText(int slot, uint version, ReadOnlySpan<byte> record, int length, out bool compressed)
    {
        byte policy = record[6];
        byte codec = record[7];
        int packedLength = BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
        if (length > MaximumTextBytes || policy > 1 || (policy != 0 && version != 2))
            throw InvalidSlot(slot, "invalid text length or compression policy.");

        compressed = codec != 0;
        byte[] bytes;
        if (compressed)
        {
            if (codec != 1 || policy != 1 || packedLength == 0 || packedLength >= length)
                throw InvalidSlot(slot, "invalid compressed text metadata.");
            bytes = DecodeCompact(slot, record.Slice(PayloadOffset, packedLength), length);
        }
        else
        {
            if (packedLength != 0)
                throw InvalidSlot(slot, "uncompressed text contains a packed length.");
            bytes = record.Slice(PayloadOffset, length).ToArray();
        }

        DecodeUtf8(slot, bytes, "text content");
        return bytes;
    }

    private static byte[] DecodeCompact(int slot, ReadOnlySpan<byte> encoded, int length)
    {
        // Compact v2 combines literal groups of 1–128 bytes and RLE runs of 3–130.
        var decoded = new byte[length];
        int cursor = 0;
        int written = 0;
        while (cursor < encoded.Length)
        {
            byte control = encoded[cursor++];
            bool run = (control & 0x80) != 0;
            int count = (control & 0x7f) + (run ? 3 : 1);
            int inputBytes = run ? 1 : count;
            if (inputBytes > encoded.Length - cursor || count > decoded.Length - written)
                throw InvalidSlot(slot, "compressed text exceeds its declared bounds.");

            Span<byte> destination = decoded.AsSpan(written, count);
            if (run)
                destination.Fill(encoded[cursor]);
            else
                encoded.Slice(cursor, count).CopyTo(destination);
            cursor += inputBytes;
            written += count;
        }

        if (written != decoded.Length)
            throw InvalidSlot(slot, "compressed text is shorter than its declared length.");
        return decoded;
    }

    private static byte[] ReadBinary(int slot, uint version, ReadOnlySpan<byte> record, ReadOnlySpan<byte> image, int length)
    {
        int bank = record[6];
        if (version != 2 || length is < 1 or > MaximumBinaryBytes || bank > 1 || record[7] != 0 ||
            record[PayloadOffset..].IndexOfAnyExcept((byte)0) >= 0)
            throw InvalidSlot(slot, "invalid binary file metadata.");

        int firstSector = CatalogSlots + 1 + ((slot - 1) * 2 + bank) * BinaryBankSectors;
        ReadOnlySpan<byte> payload = image.Slice(firstSector * SectorSize, length);
        if (ComputeCrc32(payload) != BinaryPrimitives.ReadUInt32LittleEndian(record[8..]))
            throw InvalidSlot(slot, "binary payload checksum mismatch.");
        return payload.ToArray();
    }

    private static string DecodeUtf8(int slot, ReadOnlySpan<byte> source, string field)
    {
        try { return StrictUtf8.GetString(source); }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException($"ArcticFS catalog slot {slot} contains invalid UTF-8 in the {field}.", exception);
        }
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> source, bool zeroRecordChecksum = false)
    {
        uint crc = uint.MaxValue;
        for (int offset = 0; offset < source.Length; offset++)
        {
            byte value = zeroRecordChecksum && offset is >= RecordChecksumOffset and < RecordChecksumOffset + sizeof(uint)
                ? (byte)0 : source[offset];
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        return ~crc;
    }

    private static InvalidDataException InvalidSlot(int slot, string detail) =>
        new($"ArcticFS catalog slot {slot} · {detail}");
}
