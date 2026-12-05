using ArcticC.Compiler;
using ArcticC.Projects;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Tests;

public sealed class BootImageInspectorTests : IDisposable
{
    private const uint Magic = 0x1BADB002;
    private const uint LoadAddress = 0x100000;
    private const int SegmentOffset = 4096;
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("arcticc-inspection-tests-");

    [Fact]
    public void ReadsRawAddressesAndHashesExactBytesWithoutChangingTheFile()
    {
        byte[] raw = Raw();
        string path = Save("kernel.bin", raw);

        BootImageInspection result = BootImageInspector.Inspect(path);

        Assert.Equal(path, result.Path);
        Assert.Equal(BootImageFormat.Multiboot, result.Format);
        Assert.Equal(raw.LongLength, result.FileSize);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(raw)), result.Sha256);
        Assert.Equal(LoadAddress + 32, result.EntryAddress);
        Assert.Equal(0, result.MultibootHeaderOffset);
        Assert.Equal(0x10000u, result.MultibootFlags);
        Assert.Null(result.Framebuffer);
        Assert.False(result.HasSectionTable);
        Assert.Equal(new BootImageLoadSegment(0, LoadAddress, LoadAddress, 96, 96, true, true, true),
            Assert.Single(result.LoadSegments));
        Assert.Equal(raw, File.ReadAllBytes(path));
    }

    [Fact]
    public void ReadsOffsetRawHeaderWithFramebufferRequestAndZeroFill()
    {
        int headerOffset = 16;
        byte[] raw = Raw(0x10007, headerOffset);
        Set32(raw, headerOffset + 20, LoadAddress + 80);
        Set32(raw, headerOffset + 24, LoadAddress + 128);
        Set32(raw, headerOffset + 36, 1024);
        Set32(raw, headerOffset + 40, 768);
        Set32(raw, headerOffset + 44, 32);

        BootImageInspection result = Inspect("display.bin", raw);

        Assert.Equal(headerOffset, result.MultibootHeaderOffset);
        Assert.Equal(new BootImageFramebufferRequest(0, 1024, 768, 32), result.Framebuffer);
        Assert.Equal(new BootImageLoadSegment(0, LoadAddress, LoadAddress, 80, 128, true, true, true),
            Assert.Single(result.LoadSegments));
    }

    [Fact]
    public void ReadsProductionElfWriterOutputAndDistinguishesTheFileHashes()
    {
        byte[] raw = Raw();
        string rawPath = Save("kernel.bin", raw);
        string elfPath = Path.Combine(scratch.FullName, "kernel.elf");
        ElfBootImage.Write(rawPath, elfPath, LoadAddress, LoadAddress + 32);

        BootImageInspection result = BootImageInspector.Inspect(elfPath);

        Assert.Equal(BootImageFormat.Elf, result.Format);
        Assert.Equal(4096, result.MultibootHeaderOffset);
        Assert.Equal(0u, result.MultibootFlags);
        Assert.Equal(LoadAddress + 32, result.EntryAddress);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(elfPath))), result.Sha256);
        Assert.NotEqual(BootImageInspector.Inspect(rawPath).Sha256, result.Sha256);
        Assert.Equal(new BootImageLoadSegment(SegmentOffset, LoadAddress, LoadAddress, 96, 96, true, true, true),
            Assert.Single(result.LoadSegments));
        Assert.False(result.HasSectionTable);
    }

    [Fact]
    public void ReadsTablesOutsideTheMultibootSearchWindowInTheSameStream()
    {
        // This valid program table straddles the boundary between two hash reads.
        byte[] elf = Elf(73720, 75000);
        BootImageInspection result = Inspect("tables.elf", elf);

        Assert.True(result.HasSectionTable);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(elf)), result.Sha256);
        Assert.Equal(new BootImageLoadSegment(SegmentOffset, LoadAddress, LoadAddress, 96, 128, true, false, true),
            Assert.Single(result.LoadSegments));
    }

    [Theory]
    [InlineData(8, 0u, "checksum")]
    [InlineData(12, 0u, "load address")]
    [InlineData(20, LoadAddress + 1024, "load or zero-fill")]
    [InlineData(24, LoadAddress + 2, "zero-fill")]
    [InlineData(28, LoadAddress + 96, "entry point")]
    [InlineData(28, LoadAddress + 4, "entry point")]
    public void RejectsMalformedRawAddressesAndChecksum(int word, uint value, string error)
    {
        byte[] raw = Raw();
        Set32(raw, word, value);

        Assert.Contains(error, Assert.Throws<InvalidDataException>(() => Inspect("bad.bin", raw)).Message);
    }

    [Fact]
    public void RejectsTruncatedAndMisalignedMultibootHeaders()
    {
        Assert.Contains("truncated", Assert.Throws<InvalidDataException>(() => Inspect("short.bin", Raw()[..12])).Message);
        Assert.Contains("aligned", Assert.Throws<InvalidDataException>(() => Inspect("odd.bin", Raw(offset: 1))).Message);
    }

    [Theory]
    [InlineData(18, 62u, "little-endian 32-bit x86")]
    [InlineData(28, uint.MaxValue, "program header table")]
    [InlineData(32, 5000u, "section header table")]
    [InlineData(52, 2u, "dynamic loader")]
    [InlineData(56, uint.MaxValue, "load segment")]
    [InlineData(64, 0xFFFFFFFEu, "32-bit address")]
    [InlineData(72, 12u, "load segment")]
    [InlineData(76, 4u, "executable")]
    [InlineData(80, 3u, "alignment")]
    [InlineData(24, LoadAddress + 96, "executable")]
    public void RejectsMalformedElfHeaderAndSegmentBounds(int word, uint value, string error)
    {
        byte[] elf = Elf();
        Set32(elf, word, value);

        Assert.Contains(error, Assert.Throws<InvalidDataException>(() => Inspect("bad.elf", elf)).Message);
    }

    [Fact]
    public void RejectsShortElfHeaderAndNonEmptyNullSection()
    {
        Assert.Contains("ELF header is truncated", Assert.Throws<InvalidDataException>(() => Inspect("short.elf", Elf()[..12])).Message);
        byte[] elf = Elf(52, 96);
        elf[96] = 1;
        Assert.Contains("first ELF section", Assert.Throws<InvalidDataException>(() => Inspect("bad.elf", elf)).Message);
    }

    [Fact]
    public void RejectsNonregularPathsAndHonorsCancellation()
    {
        string path = Save("kernel.bin", Raw());
        var cancellation = new CancellationToken(canceled: true);

        Assert.Throws<OperationCanceledException>(() => BootImageInspector.Inspect(path, cancellation));
        Assert.Throws<InvalidDataException>(() => BootImageInspector.Inspect(scratch.FullName));
        if (OperatingSystem.IsWindows())
        {
            // Validate the device namespace before the API can attempt a filesystem open.
            Assert.Throws<InvalidDataException>(() => BootImageInspector.Inspect(@"\\.\ArcticCTestDevice"));
            Assert.Throws<InvalidDataException>(() => BootImageInspector.Inspect(@"\\?\GLOBALROOT\Device\ArcticCTestDevice"));
            Assert.Throws<InvalidDataException>(() => BootImageInspector.Inspect(@"\\?\ArcticCTestDevice"));
            Assert.Throws<InvalidDataException>(() => BootImageInspector.Inspect(@"\\localhost\pipe\ArcticCTestDevice"));
        }
    }

    private BootImageInspection Inspect(string name, byte[] bytes) => BootImageInspector.Inspect(Save(name, bytes));

    private string Save(string name, byte[] bytes)
    {
        string path = Path.Combine(scratch.FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Raw(uint flags = 0x10000, int offset = 0)
    {
        byte[] raw = new byte[96];
        WriteMultiboot(raw, offset, flags);
        Set32(raw, offset + 12, LoadAddress + (uint)offset);
        Set32(raw, offset + 16, LoadAddress);
        Set32(raw, offset + 28, LoadAddress + (uint)offset + ((flags & 4) == 0 ? 32u : 48u));
        return raw;
    }

    private static byte[] Elf(int programOffset = 52, int sectionOffset = 0)
    {
        var elf = new byte[Math.Max(SegmentOffset + 96, Math.Max(programOffset + 32, sectionOffset + 40))];
        "\u007fELF\u0001\u0001\u0001"u8.CopyTo(elf);
        Set16(elf, 16, 2);
        Set16(elf, 18, 3);
        Set32(elf, 20, 1);
        Set32(elf, 24, LoadAddress + 32);
        Set32(elf, 28, (uint)programOffset);
        Set16(elf, 40, 52);
        Set16(elf, 42, 32);
        Set16(elf, 44, 1);
        if (sectionOffset != 0)
        {
            Set32(elf, 32, (uint)sectionOffset);
            Set16(elf, 46, 40);
            Set16(elf, 48, 1);
        }
        Set32(elf, programOffset, 1);
        Set32(elf, programOffset + 4, SegmentOffset);
        Set32(elf, programOffset + 8, LoadAddress);
        Set32(elf, programOffset + 12, LoadAddress);
        Set32(elf, programOffset + 16, 96);
        Set32(elf, programOffset + 20, 128);
        Set32(elf, programOffset + 24, 5);
        Set32(elf, programOffset + 28, 4096);
        WriteMultiboot(elf, SegmentOffset, 0);
        return elf;
    }

    private static void WriteMultiboot(byte[] data, int offset, uint flags)
    {
        Set32(data, offset, Magic);
        Set32(data, offset + 4, flags);
        Set32(data, offset + 8, unchecked(0u - Magic - flags));
    }

    private static void Set16(byte[] data, int offset, ushort value) => WriteUInt16LittleEndian(data.AsSpan(offset), value);
    private static void Set32(byte[] data, int offset, uint value) => WriteUInt32LittleEndian(data.AsSpan(offset), value);

    public void Dispose() => scratch.Delete(recursive: true);
}
