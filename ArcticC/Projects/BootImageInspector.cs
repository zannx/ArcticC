using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Projects;

internal sealed record BootImageLoadSegment(long FileOffset, uint VirtualAddress, uint PhysicalAddress,
    uint FileSize, uint MemorySize, bool Executable, bool Writable, bool Readable);

internal sealed record BootImageFramebufferRequest(uint ModeType, uint Width, uint Height, uint Depth);

internal sealed record BootImageInspection(string Path, BootImageFormat Format, long FileSize, string Sha256, uint EntryAddress,
    int MultibootHeaderOffset, uint MultibootFlags, IReadOnlyList<BootImageLoadSegment> LoadSegments,
    BootImageFramebufferRequest? Framebuffer, bool HasSectionTable);

internal static class BootImageInspector
{
    private const int MultibootSearchBytes = 8192;
    private const uint MultibootMagic = 0x1BADB002;
    private const uint MultibootAddressFlag = 1u << 16;
    private const uint MultibootVideoFlag = 1u << 2;
    private const uint SupportedMultibootFlags = MultibootAddressFlag | 7u;
    private const int MinimumMultibootHeaderBytes = 12;
    private const int ElfHeaderBytes = 52;
    private const int ProgramHeaderBytes = 32;
    private const int SectionHeaderBytes = 40;
    private const int MaximumProgramHeaders = 1024;
    private const ulong AddressSpaceSize = 1ul << 32;

    internal static BootImageInspection Inspect(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullPath = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() && IsWindowsDevicePath(fullPath))
            throw Invalid("Choose a regular boot image file.");
        var file = new FileInfo(fullPath);
        if ((File.GetAttributes(fullPath) & (FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint)) != 0)
            throw Invalid("Choose a regular boot image file.");
        // Normal devices and pipes have no regular-file length. Reject them before opening.
        if (file.Length < MinimumMultibootHeaderBytes)
            throw Invalid("The file is too short for a Multiboot header.");

        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        long fileSize = stream.Length;
        if (fileSize < MinimumMultibootHeaderBytes || fileSize > uint.MaxValue)
            throw Invalid("The file length is outside the supported 32-bit boot image range.");

        var prefix = new byte[(int)Math.Min(MultibootSearchBytes, fileSize)];
        try { stream.ReadExactly(prefix); }
        catch (EndOfStreamException) { throw Invalid("The boot image was truncated while reading its header."); }

        bool isElf = prefix.AsSpan().StartsWith("\u007fELF"u8);
        ElfTables? tables = isElf ? ReadElfTables(prefix, fileSize) : null;
        MultibootHeader header = ReadMultiboot(prefix, isElf);
        BootImageLoadSegment? raw = isElf ? null : ReadRawSegment(prefix, header, fileSize);
        string digest = HashAndReadTables(stream, fileSize, prefix, tables, cancellationToken);

        IReadOnlyList<BootImageLoadSegment> segments = tables is null ? Array.AsReadOnly(new[] { raw! }) :
            ReadElfSegments(tables, fileSize, header);
        uint entry = tables?.Entry ?? ReadUInt32LittleEndian(prefix.AsSpan(header.Offset + 28));
        return new(fullPath, isElf ? BootImageFormat.Elf : BootImageFormat.Multiboot, fileSize, digest,
            entry, header.Offset, header.Flags, segments, header.Framebuffer, tables?.FirstSection is not null);
    }

    private static MultibootHeader ReadMultiboot(ReadOnlySpan<byte> prefix, bool elf)
    {
        bool badChecksum = false;
        for (int offset = 0; offset <= prefix.Length - MinimumMultibootHeaderBytes; offset += sizeof(uint))
        {
            ReadOnlySpan<byte> data = prefix[offset..];
            if (ReadUInt32LittleEndian(data) != MultibootMagic)
                continue;
            uint flags = ReadUInt32LittleEndian(data[4..]);
            uint checksum = ReadUInt32LittleEndian(data[8..]);
            if (unchecked(MultibootMagic + flags + checksum) != 0)
            {
                badChecksum = true;
                continue;
            }
            if ((flags & ~SupportedMultibootFlags) != 0)
                throw Invalid("The Multiboot header contains unsupported flags.");

            bool hasAddresses = (flags & MultibootAddressFlag) != 0;
            if (elf == hasAddresses)
                throw Invalid(elf ? "ELF boot images must use ELF load addresses." : "A raw Multiboot image requires load and entry addresses.");
            bool hasVideo = (flags & MultibootVideoFlag) != 0;
            int length = hasVideo ? 48 : hasAddresses ? 32 : MinimumMultibootHeaderBytes;
            if (data.Length < length)
                throw Invalid("The Multiboot header is truncated or extends beyond the first 8192 bytes.");

            BootImageFramebufferRequest? framebuffer = null;
            if (hasVideo)
            {
                uint modeType = ReadUInt32LittleEndian(data[32..]);
                if (modeType > 1)
                    throw Invalid("The Multiboot framebuffer mode type is invalid.");
                framebuffer = new(modeType, ReadUInt32LittleEndian(data[36..]), ReadUInt32LittleEndian(data[40..]),
                    ReadUInt32LittleEndian(data[44..]));
            }
            return new(offset, length, flags, framebuffer);
        }

        throw Invalid(badChecksum ? "The Multiboot header checksum is invalid." :
            "An aligned Multiboot v1 header was not found in the first 8192 bytes.");
    }

    private static BootImageLoadSegment ReadRawSegment(ReadOnlySpan<byte> prefix, MultibootHeader header, long fileSize)
    {
        ReadOnlySpan<byte> data = prefix[header.Offset..];
        uint headerAddress = ReadUInt32LittleEndian(data[12..]);
        uint loadAddress = ReadUInt32LittleEndian(data[16..]);
        uint loadEnd = ReadUInt32LittleEndian(data[20..]);
        uint zeroFillEnd = ReadUInt32LittleEndian(data[24..]);
        uint entry = ReadUInt32LittleEndian(data[28..]);

        if (headerAddress < loadAddress || headerAddress - loadAddress > (uint)header.Offset ||
            loadEnd != 0 && loadEnd <= loadAddress)
            throw Invalid("The Multiboot load address range is invalid.");

        long offset = header.Offset - (long)(headerAddress - loadAddress);
        ulong mappedFileBytes = loadEnd == 0 ? (ulong)(fileSize - offset) : loadEnd - loadAddress;
        ulong mappedFileEnd = loadAddress + mappedFileBytes;
        ulong mappedMemoryEnd = zeroFillEnd == 0 ? mappedFileEnd : zeroFillEnd;
        if (!Within((ulong)offset, mappedFileBytes, (ulong)fileSize) || mappedFileEnd > AddressSpaceSize ||
            mappedMemoryEnd < mappedFileEnd || mappedMemoryEnd - loadAddress > uint.MaxValue ||
            (ulong)headerAddress + (uint)header.Length > mappedFileEnd)
            throw Invalid("The Multiboot load or zero-fill range is outside the image or 32-bit address space.");
        if (entry < loadAddress || entry >= mappedFileEnd ||
            entry >= headerAddress && entry < (ulong)headerAddress + (uint)header.Length)
            throw Invalid("The Multiboot entry point is not inside the loaded kernel code.");

        return new(offset, loadAddress, loadAddress, (uint)mappedFileBytes, (uint)(mappedMemoryEnd - loadAddress),
            Executable: true, Writable: true, Readable: true);
    }

    private static ElfTables ReadElfTables(ReadOnlySpan<byte> prefix, long fileSize)
    {
        if (prefix.Length < ElfHeaderBytes)
            throw Invalid("The ELF header is truncated.");
        if (prefix[4] != 1 || prefix[5] != 1 || prefix[6] != 1 ||
            ReadUInt16LittleEndian(prefix[16..]) != 2 || ReadUInt16LittleEndian(prefix[18..]) != 3 ||
            ReadUInt32LittleEndian(prefix[20..]) != 1 || ReadUInt16LittleEndian(prefix[40..]) != ElfHeaderBytes)
            throw Invalid("The ELF image must be a little-endian 32-bit x86 executable.");

        uint entry = ReadUInt32LittleEndian(prefix[24..]);
        uint programOffset = ReadUInt32LittleEndian(prefix[28..]);
        uint sectionOffset = ReadUInt32LittleEndian(prefix[32..]);
        int programCount = ReadUInt16LittleEndian(prefix[44..]);
        int sectionCount = ReadUInt16LittleEndian(prefix[48..]);
        int sectionNames = ReadUInt16LittleEndian(prefix[50..]);
        if (programCount is 0 or > MaximumProgramHeaders || ReadUInt16LittleEndian(prefix[42..]) != ProgramHeaderBytes ||
            programOffset < ElfHeaderBytes || !Within(programOffset, (uint)programCount * ProgramHeaderBytes, (ulong)fileSize))
            throw Invalid("The ELF program header table is outside the image or unsupported.");

        FileRange? firstSection = null;
        if (sectionOffset == 0)
        {
            if (sectionCount != 0 || sectionNames != 0)
                throw Invalid("The ELF section header table is missing.");
        }
        else
        {
            if (sectionOffset < ElfHeaderBytes || sectionCount == 0 || sectionNames >= sectionCount ||
                ReadUInt16LittleEndian(prefix[46..]) != SectionHeaderBytes ||
                !Within(sectionOffset, (uint)sectionCount * SectionHeaderBytes, (ulong)fileSize))
                throw Invalid("The ELF section header table is outside the image or unsupported.");
            firstSection = new(sectionOffset, new byte[SectionHeaderBytes]);
        }

        return new(entry, new FileRange(programOffset, new byte[programCount * ProgramHeaderBytes]), firstSection);
    }

    private static IReadOnlyList<BootImageLoadSegment> ReadElfSegments(ElfTables tables, long fileSize, MultibootHeader header)
    {
        if (tables.FirstSection is { } section && section.Data.AsSpan().ContainsAnyExcept((byte)0))
            throw Invalid("The first ELF section header must be empty.");

        var segments = new List<BootImageLoadSegment>();
        bool entryIsExecutable = false;
        bool headerIsLoaded = false;
        ReadOnlySpan<byte> data = tables.ProgramHeaders.Data;
        for (int index = 0; index < data.Length; index += ProgramHeaderBytes)
        {
            ReadOnlySpan<byte> row = data.Slice(index, ProgramHeaderBytes);
            uint type = ReadUInt32LittleEndian(row);
            if (type is 2 or 3) // PT_DYNAMIC or PT_INTERP
                throw Invalid("The ELF boot image cannot use a dynamic loader.");
            if (type != 1) // PT_LOAD
                continue;

            uint offset = ReadUInt32LittleEndian(row[4..]);
            uint virtualAddress = ReadUInt32LittleEndian(row[8..]);
            uint physicalAddress = ReadUInt32LittleEndian(row[12..]);
            uint fileBytes = ReadUInt32LittleEndian(row[16..]);
            uint memoryBytes = ReadUInt32LittleEndian(row[20..]);
            uint flags = ReadUInt32LittleEndian(row[24..]);
            uint alignment = ReadUInt32LittleEndian(row[28..]);
            if (fileBytes > memoryBytes || !Within(offset, fileBytes, (ulong)fileSize) ||
                !Within(virtualAddress, memoryBytes, AddressSpaceSize) ||
                !Within(physicalAddress, memoryBytes, AddressSpaceSize))
                throw Invalid("An ELF load segment is outside the image or 32-bit address space.");
            if (alignment > 1 && ((alignment & (alignment - 1)) != 0 || virtualAddress % alignment != offset % alignment))
                throw Invalid("An ELF load segment has invalid alignment.");

            bool executable = (flags & 1) != 0;
            segments.Add(new(offset, virtualAddress, physicalAddress, fileBytes, memoryBytes, executable,
                (flags & 2) != 0, (flags & 4) != 0));
            ulong segmentEnd = (ulong)offset + fileBytes;
            headerIsLoaded |= header.Offset >= offset && (ulong)(header.Offset + header.Length) <= segmentEnd;
            if (executable && tables.Entry >= virtualAddress && (ulong)tables.Entry - virtualAddress < fileBytes)
            {
                ulong entryOffset = (ulong)offset + tables.Entry - virtualAddress;
                entryIsExecutable |= entryOffset < (uint)header.Offset || entryOffset >= (uint)(header.Offset + header.Length);
            }
        }

        if (segments.Count == 0 || !entryIsExecutable)
            throw Invalid("The ELF entry point is not inside an executable, file-backed load segment.");
        if (!headerIsLoaded)
            throw Invalid("The Multiboot header is not contained in an ELF load segment.");
        return segments.AsReadOnly();
    }

    private static string HashAndReadTables(FileStream stream, long length, ReadOnlySpan<byte> prefix,
        ElfTables? tables, CancellationToken cancellationToken)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Consume(prefix, 0);
        var buffer = new byte[64 * 1024];
        long position = prefix.Length;
        while (position < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int size = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
            if (size == 0)
                throw Invalid("The boot image was truncated during inspection.");
            Consume(buffer.AsSpan(0, size), position);
            position += size;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (stream.Length != length)
            throw Invalid("The boot image changed size during inspection.");
        return Convert.ToHexString(hash.GetHashAndReset());

        void Consume(ReadOnlySpan<byte> bytes, long start)
        {
            hash.AppendData(bytes);
            if (tables is null)
                return;
            CopyRange(tables.ProgramHeaders, bytes, start);
            if (tables.FirstSection is { } section)
                CopyRange(section, bytes, start);
        }
    }

    private static void CopyRange(FileRange range, ReadOnlySpan<byte> bytes, long start)
    {
        long left = Math.Max(range.Offset, start);
        long right = Math.Min(range.Offset + range.Data.Length, start + bytes.Length);
        if (left < right)
            bytes.Slice((int)(left - start), (int)(right - left)).CopyTo(range.Data.AsSpan((int)(left - range.Offset)));
    }

    private static bool IsWindowsDevicePath(string path)
    {
        path = path.Replace('/', '\\');
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.IndexOf(':', 2) >= 0)
            return true;

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            int serverEnd = path.IndexOf('\\', 2);
            if (serverEnd >= 0)
            {
                ReadOnlySpan<char> shareAndPath = path.AsSpan(serverEnd + 1);
                int shareEnd = shareAndPath.IndexOf('\\');
                ReadOnlySpan<char> share = shareEnd < 0 ? shareAndPath : shareAndPath[..shareEnd];
                if (share.Equals("pipe", StringComparison.OrdinalIgnoreCase) ||
                    share.Equals("mailslot", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        // DOS device names can alias a device even when followed by a filename extension.
        ReadOnlySpan<char> name = Path.GetFileName(path);
        int dot = name.IndexOf('.');
        if (dot >= 0)
            name = name[..dot];
        name = name.TrimEnd();
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase) || name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AUX", StringComparison.OrdinalIgnoreCase) || name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) || name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
            return true;
        return name.Length == 4 &&
            (name[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || name[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase)) &&
            name[3] is >= '1' and <= '9' or '\u00B9' or '\u00B2' or '\u00B3';
    }

    private static bool Within(ulong start, ulong size, ulong limit) => start <= limit && size <= limit - start;
    private static InvalidDataException Invalid(string message) => new(message);

    private sealed record MultibootHeader(int Offset, int Length, uint Flags, BootImageFramebufferRequest? Framebuffer);
    private sealed record FileRange(long Offset, byte[] Data);
    private sealed record ElfTables(uint Entry, FileRange ProgramHeaders, FileRange? FirstSection);
}
