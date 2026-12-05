using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Compiler;

internal static class ElfBootImage
{
    private const int FileHeaderSize = 52;
    private const int ProgramHeaderSize = 32;
    private const int SegmentOffset = 4096;
    private const int SegmentAlignment = 4096;

    internal static void Write(string kernelPath, string elfPath, uint loadAddress, uint entryAddress)
    {
        using FileStream kernel = File.OpenRead(kernelPath);
        if (kernel.Length > uint.MaxValue - loadAddress)
            throw new NativeCompilationException("The freestanding kernel exceeds the ELF32 address space.");

        uint segmentSize = (uint)kernel.Length;
        Span<byte> headers = stackalloc byte[FileHeaderSize + ProgramHeaderSize];
        headers.Clear();
        WriteFileHeader(headers[..FileHeaderSize], entryAddress);
        WriteLoadSegment(headers[FileHeaderSize..], loadAddress, segmentSize);

        Span<byte> multiboot = stackalloc byte[12];
        kernel.ReadExactly(multiboot);
        uint magic = ReadUInt32LittleEndian(multiboot);
        // The ELF program headers supply the load and entry addresses. The Multiboot header
        // is still word-aligned and inside the initial 8192-byte search window.
        WriteUInt32LittleEndian(multiboot[4..], 0);
        WriteUInt32LittleEndian(multiboot[8..], unchecked(0u - magic));

        using var elf = new FileStream(elfPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        elf.Write(headers);
        elf.SetLength(SegmentOffset);
        elf.Position = SegmentOffset;
        elf.Write(multiboot);
        kernel.CopyTo(elf);
    }

    private static void WriteFileHeader(Span<byte> header, uint entryAddress)
    {
        "\u007fELF"u8.CopyTo(header);
        header[4] = 1; // ELFCLASS32
        header[5] = 1; // ELFDATA2LSB
        header[6] = 1; // EV_CURRENT
        WriteUInt16LittleEndian(header[16..], 2); // ET_EXEC
        WriteUInt16LittleEndian(header[18..], 3); // EM_386
        WriteUInt32LittleEndian(header[20..], 1); // EV_CURRENT
        WriteUInt32LittleEndian(header[24..], entryAddress);
        WriteUInt32LittleEndian(header[28..], FileHeaderSize);
        WriteUInt16LittleEndian(header[40..], FileHeaderSize);
        WriteUInt16LittleEndian(header[42..], ProgramHeaderSize);
        WriteUInt16LittleEndian(header[44..], 1);
    }

    private static void WriteLoadSegment(Span<byte> header, uint loadAddress, uint segmentSize)
    {
        WriteUInt32LittleEndian(header, 1); // PT_LOAD
        WriteUInt32LittleEndian(header[4..], SegmentOffset);
        WriteUInt32LittleEndian(header[8..], loadAddress);
        WriteUInt32LittleEndian(header[12..], loadAddress);
        WriteUInt32LittleEndian(header[16..], segmentSize);
        WriteUInt32LittleEndian(header[20..], segmentSize);
        WriteUInt32LittleEndian(header[24..], 7); // PF_R | PF_W | PF_X
        WriteUInt32LittleEndian(header[28..], SegmentAlignment);
    }
}
