using System.Security.Cryptography;
using System.Text;
using ArcticC.Syntax;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Compiler;

internal sealed record FreestandingDebugSource(string Path, string Sha256, string Text, ReadOnlyMemory<byte> Bytes);

internal sealed class FreestandingDebugBuild(string symbolPath)
{
    private readonly Dictionary<string, FreestandingDebugSource> sources = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    internal string SymbolPath { get; } = Path.GetFullPath(symbolPath);
    internal IReadOnlyList<FreestandingDebugSource> Sources => Array.AsReadOnly(sources.Values.ToArray());
    internal string ImageSha256 { get; private set; } = string.Empty;
    internal string SymbolSha256 { get; private set; } = string.Empty;
    internal uint EntryAddress { get; private set; }

    internal IReadOnlyList<Statement> ReadSource(string sourcePath)
    {
        string path = Path.GetFullPath(sourcePath);
        if (!sources.TryGetValue(path, out FreestandingDebugSource? source))
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var reader = new StreamReader(new MemoryStream(bytes, writable: false), Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);
            source = new(path, Convert.ToHexString(SHA256.HashData(bytes)), reader.ReadToEnd(), bytes);
            sources.Add(path, source);
        }
        return Parser.Parse(Lexer.Tokenize(source.Text, source.Path));
    }

    internal void VerifyArtifacts(string bootImage, string symbols, uint loadAddress, uint entryAddress)
    {
        byte[] image = File.ReadAllBytes(bootImage);
        byte[] elf = File.ReadAllBytes(symbols);
        VerifyElf(elf, image, loadAddress, entryAddress);
        ImageSha256 = Convert.ToHexString(SHA256.HashData(image));
        SymbolSha256 = Convert.ToHexString(SHA256.HashData(elf));
        EntryAddress = entryAddress;
    }

    private static void VerifyElf(ReadOnlySpan<byte> elf, ReadOnlySpan<byte> image, uint loadAddress, uint entryAddress)
    {
        const int elfHeaderSize = 52;
        const int sectionHeaderSize = 40;
        if (elf.Length < elfHeaderSize || !elf.StartsWith("\u007fELF\u0001\u0001\u0001"u8) ||
            ReadUInt16LittleEndian(elf[16..]) != 2 || ReadUInt16LittleEndian(elf[18..]) != 3 ||
            ReadUInt32LittleEndian(elf[24..]) != entryAddress ||
            ReadUInt16LittleEndian(elf[46..]) != sectionHeaderSize)
            throw InvalidSymbols("The symbols must be an x86 ELF32 executable with the kernel's entry address.");

        uint tableOffset = ReadUInt32LittleEndian(elf[32..]);
        int sectionCount = ReadUInt16LittleEndian(elf[48..]);
        int nameIndex = ReadUInt16LittleEndian(elf[50..]);
        if (sectionCount <= 1 || nameIndex == 0 || nameIndex >= sectionCount)
            throw InvalidSymbols("The debug section table is missing.");

        ReadOnlySpan<byte> sections = Slice(elf, tableOffset, (uint)(sectionCount * sectionHeaderSize));
        ReadOnlySpan<byte> names = SectionBytes(elf, sections.Slice(nameIndex * sectionHeaderSize, sectionHeaderSize));
        bool textFound = false, linesFound = false, symbolsFound = false, frameFound = false;
        for (int index = 1; index < sectionCount; index++)
        {
            ReadOnlySpan<byte> section = sections.Slice(index * sectionHeaderSize, sectionHeaderSize);
            uint nameOffset = ReadUInt32LittleEndian(section);
            if (nameOffset >= names.Length)
                throw InvalidSymbols("A debug section name is outside its table.");
            ReadOnlySpan<byte> name = names[(int)nameOffset..];
            int terminator = name.IndexOf((byte)0);
            if (terminator < 0)
                throw InvalidSymbols("A debug section name is truncated.");
            name = name[..terminator];

            if (name.SequenceEqual(".text"u8))
            {
                if (textFound || ReadUInt32LittleEndian(section[4..]) != 1 ||
                    (ReadUInt32LittleEndian(section[8..]) & 6) != 6 ||
                    ReadUInt32LittleEndian(section[12..]) != loadAddress || !SectionBytes(elf, section).SequenceEqual(image))
                    throw InvalidSymbols("The ELF code bytes or load address differ from the Multiboot image.");
                textFound = true;
            }
            else if (name.SequenceEqual(".debug_line"u8))
                linesFound = !SectionBytes(elf, section).IsEmpty;
            else if (name.SequenceEqual(".debug_frame"u8))
                frameFound = !SectionBytes(elf, section).IsEmpty;
            else if (name.SequenceEqual(".symtab"u8))
                symbolsFound = ReadUInt32LittleEndian(section[4..]) == 2 && !SectionBytes(elf, section).IsEmpty;
        }
        if (!textFound || !linesFound || !symbolsFound || !frameFound)
            throw InvalidSymbols("The kernel's code, DWARF source lines, frame information, or symbol table is missing.");
    }

    private static ReadOnlySpan<byte> SectionBytes(ReadOnlySpan<byte> file, ReadOnlySpan<byte> header) =>
        Slice(file, ReadUInt32LittleEndian(header[16..]), ReadUInt32LittleEndian(header[20..]));

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> file, uint offset, uint count)
    {
        if ((ulong)offset + count > (ulong)file.Length)
            throw InvalidSymbols("The debug section is outside the ELF file.");
        return file.Slice((int)offset, (int)count);
    }

    private static NativeCompilationException InvalidSymbols(string detail) =>
        new($"Cannot use the kernel's debug symbols. {detail}");
}
