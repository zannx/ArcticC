using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingDiskCatalogTests
{
    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    public void ReadsBothEmptyVolumeVersionsAndFingerprintsTheFullSnapshot(uint version)
    {
        byte[] image = CreateImage(version);
        image[^1] = 27; // Outside the catalog and any active data bank.

        FreestandingDiskCatalog catalog = FreestandingDiskCatalog.Parse(image);

        Assert.Equal(version, catalog.Version);
        Assert.Empty(catalog.Entries);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(image)), catalog.Sha256);
    }

    [Fact]
    public void ReadsV1TextAndEmptyFilesWithExactBytesAndCaseSensitivePaths()
    {
        byte[] image = CreateImage(1);
        byte[] text = Encoding.UTF8.GetBytes("Živjo!\r\nNič\0\n");
        AddRecord(image, 1, 2, "/Dijaki/Črt.txt", text.Length, text);
        AddRecord(image, 41, 1, "/Dijaki");
        AddRecord(image, 19, 2, "/Dijaki/črt.txt");
        AddRecord(image, 7, 2, "/CON.txt", 1, "x"u8);
        Slot(image, 1)[4] = 0x21; // archive and read-only
        string expectedDigest = Convert.ToHexString(SHA256.HashData(image));

        FreestandingDiskCatalog catalog = FreestandingDiskCatalog.Parse(image);
        image.AsSpan().Clear();
        byte[] returned = catalog.ReadFile("/Dijaki/Črt.txt");
        returned.AsSpan().Clear();

        Assert.Equal(expectedDigest, catalog.Sha256);
        Assert.Collection(catalog.Entries,
            entry => Assert.Equal("/CON.txt", entry.Path),
            entry => Assert.Equal(FreestandingDiskEntryKind.Directory, entry.Kind),
            entry =>
            {
                Assert.Equal("/Dijaki/Črt.txt", entry.Path);
                Assert.Equal(FreestandingDiskEntryKind.TextFile, entry.Kind);
                Assert.Equal(text.Length, entry.ByteLength);
                Assert.True(entry.IsReadOnly);
                Assert.False(entry.IsCompressed);
                Assert.Equal(1, entry.Slot);
            },
            entry => Assert.Equal("/Dijaki/črt.txt", entry.Path));
        Assert.Equal(text, catalog.ReadFile("/Dijaki/Črt.txt"));
        Assert.Empty(catalog.ReadFile("/Dijaki/črt.txt"));
        Assert.Throws<InvalidOperationException>(() => catalog.ReadFile("/Dijaki"));
        Assert.Throws<InvalidOperationException>(() => catalog.ReadFile("/dijaki/Črt.txt"));
    }

    [Fact]
    public void ReadsPackedUtf8AndSelectedBinaryBankAndExposesLinksWithoutFollowingThem()
    {
        byte[] image = CreateImage(2);
        AddRecord(image, 2, 1, "/docs");
        AddRecord(image, 3, 2, "/docs/note.txt", 10, [0x85, (byte)'A', 1, 0xC4, 0x8D]);
        Slot(image, 3)[5] = 1; // deny writes through the volume's ACL
        Slot(image, 3)[6] = 1;
        Slot(image, 3)[7] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(Slot(image, 3)[8..], 5);
        Stamp(image, 3);
        AddRecord(image, 9, 3, "/shortcut", 17, "/docs/renamed.txt"u8);

        byte[] data = Enumerable.Range(0, 4120).Select(index => (byte)(index % 256)).ToArray();
        AddBinary(image, 64, "/docs/large.bin", 1, data);
        Bank(image, 64, 0).Fill(42); // An interrupted earlier write affects only the inactive bank.

        FreestandingDiskCatalog catalog = FreestandingDiskCatalog.Parse(image);

        FreestandingDiskCatalogEntry compact = Assert.Single(catalog.Entries, entry => entry.Path == "/docs/note.txt");
        Assert.True(compact.IsCompressed);
        Assert.True(compact.IsReadOnly);
        Assert.Equal(10, compact.ByteLength);
        Assert.Equal("AAAAAAAAč"u8.ToArray(), catalog.ReadFile(compact.Path));
        FreestandingDiskCatalogEntry binary = Assert.Single(catalog.Entries, entry => entry.Kind == FreestandingDiskEntryKind.BinaryFile);
        Assert.Equal(data.Length, binary.ByteLength);
        Assert.Equal(data, catalog.ReadFile(binary.Path));
        FreestandingDiskCatalogEntry link = Assert.Single(catalog.Entries, entry => entry.Kind == FreestandingDiskEntryKind.Link);
        Assert.Equal("/docs/renamed.txt", link.LinkTarget);
        Assert.Throws<InvalidOperationException>(() => catalog.ReadFile(link.Path));
    }

    [Fact]
    public void RejectsWrongVolumeVersionMagicAndExactImageLength()
    {
        AssertInvalid(new byte[512], "exactly");
        AssertInvalid(new byte[FreestandingDiskImage.ImageSize + 1], "exactly");
        AssertInvalid(new byte[FreestandingDiskImage.ImageSize], "volume");
        AssertInvalid(CreateImage(3), "version 3");
    }

    [Fact]
    public void RejectsAnInvalidV2ChecksumEvenInAnUnoccupiedSlot()
    {
        byte[] image = CreateImage(2);
        Slot(image, 53)[500] ^= 0x80;

        AssertInvalid(image, "slot 53");
        AssertInvalid(image, "catalog checksum mismatch");
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("/")]
    [InlineData("/.")]
    [InlineData("/docs/..")]
    [InlineData("/docs//notes.txt")]
    [InlineData("/docs/")]
    [InlineData("/docs\\notes.txt")]
    [InlineData("/bad\u007ftext")]
    [InlineData("/bad\0text")]
    public void RejectsNonCanonicalArcticFsPaths(string path)
    {
        byte[] image = CreateImage(1);
        AddRecord(image, 18, 2, path);

        AssertInvalid(image, "path");
    }

    [Theory]
    [InlineData(false, "entry path")]
    [InlineData(true, "text content")]
    public void RejectsInvalidUtf8(bool corruptContents, string field)
    {
        byte[] image = CreateImage(2);
        AddRecord(image, 5, 2, "/a", 1, "B"u8);
        Slot(image, 5)[corruptContents ? 80 : 17] = 0xFF;
        Stamp(image, 5);

        AssertInvalid(image, $"invalid UTF-8 in the {field}");
    }

    [Theory]
    [InlineData("none", "parent directory")]
    [InlineData("file", "parent directory")]
    [InlineData("duplicate", "duplicate path")]
    public void RejectsInvalidHierarchyAfterReadingAllSlots(string failure, string message)
    {
        byte[] image = CreateImage(2);
        AddRecord(image, 2, 2, "/docs/notes.txt");
        if (failure == "file")
            AddRecord(image, 63, 2, "/docs");
        else if (failure == "duplicate")
        {
            AddRecord(image, 7, 1, "/docs");
            AddRecord(image, 63, 2, "/docs/notes.txt");
        }

        AssertInvalid(image, message);
    }

    [Theory]
    [InlineData(1, 432, 0, "metadata")]
    [InlineData(2, 432, 2, "metadata")]
    [InlineData(1, 433, 2, "text length")]
    [InlineData(1, 432, 1, "bounds")]
    [InlineData(1, 432, 2, "shorter")]
    public void RejectsMalformedCompressedText(int codec, int length, int packedLength, string message)
    {
        byte[] image = CreateImage(2);
        AddRecord(image, 28, 2, "/compressed.txt", length, [0x80, (byte)'x']);
        Slot(image, 28)[6] = 1;
        Slot(image, 28)[7] = (byte)codec;
        BinaryPrimitives.WriteUInt16LittleEndian(Slot(image, 28)[8..], (ushort)packedLength);
        Stamp(image, 28);

        AssertInvalid(image, message);
    }

    [Theory]
    [InlineData(0, 4121)]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    public void RejectsInvalidBinaryBankOrLength(int bank, int length)
    {
        byte[] image = CreateImage(2);
        AddRecord(image, 17, 4, "/entry.bin", length);
        Slot(image, 17)[6] = (byte)bank;
        Stamp(image, 17);

        AssertInvalid(image, "binary file metadata");
    }

    [Fact]
    public void RejectsAnActiveBinaryBankWithMismatchingPayloadChecksum()
    {
        byte[] image = CreateImage(2);
        AddBinary(image, 17, "/entry.bin", 0, [0, 1, 255]);
        Bank(image, 17, 0)[1] ^= 1;

        AssertInvalid(image, "binary payload checksum mismatch");
    }

    [Theory]
    [InlineData(3, "symbolic link")]
    [InlineData(4, "binary file")]
    public void RejectsV2OnlyRecordsOnALegacyVolume(byte type, string kind)
    {
        byte[] image = CreateImage(1);
        AddRecord(image, 62, type, "/entry", 2, "/a"u8);

        AssertInvalid(image, kind);
    }

    private static void AssertInvalid(byte[] image, string expectedMessage) =>
        Assert.Contains(expectedMessage, Assert.Throws<InvalidDataException>(() => FreestandingDiskCatalog.Parse(image)).Message);

    private static byte[] CreateImage(uint version)
    {
        var image = new byte[FreestandingDiskImage.ImageSize];
        "ARCTICFS"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), version);
        if (version == 2)
            for (int slot = 1; slot <= 64; slot++)
                BinaryPrimitives.WriteUInt32LittleEndian(Slot(image, slot)[12..], 0xB2AA7578);
        return image;
    }

    private static void AddRecord(byte[] image, int slot, byte type, string path, int length = 0, ReadOnlySpan<byte> content = default)
    {
        byte[] key = Encoding.UTF8.GetBytes(path);
        Span<byte> record = Slot(image, slot);
        record[0] = type;
        record[1] = checked((byte)key.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(record[2..], checked((ushort)length));
        key.CopyTo(record[16..]);
        content.CopyTo(record[80..]);
        if (image[8] == 2)
            Stamp(image, slot);
    }

    private static void AddBinary(byte[] image, int slot, string path, byte bank, ReadOnlySpan<byte> content)
    {
        AddRecord(image, slot, 4, path, content.Length);
        Slot(image, slot)[6] = bank;
        BinaryPrimitives.WriteUInt32LittleEndian(Slot(image, slot)[8..], Crc32(content));
        content.CopyTo(Bank(image, slot, bank));
        Stamp(image, slot);
    }

    private static Span<byte> Slot(byte[] image, int slot) => image.AsSpan(slot * 512, 512);

    private static Span<byte> Bank(byte[] image, int slot, int bank) =>
        image.AsSpan((65 + 18 * (slot - 1) + 9 * bank) * 512, 9 * 512);

    private static void Stamp(byte[] image, int slot)
    {
        Span<byte> record = Slot(image, slot);
        record.Slice(12, 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(record[12..], Crc32(record));
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint state = uint.MaxValue;
        foreach (byte value in bytes)
        {
            uint tableEntry = (state ^ value) & 0xFF;
            for (int bit = 0; bit < 8; bit++)
                tableEntry = ((tableEntry & 1) * 0xEDB88320) ^ (tableEntry >> 1);
            state = (state >> 8) ^ tableEntry;
        }
        return ~state;
    }
}
