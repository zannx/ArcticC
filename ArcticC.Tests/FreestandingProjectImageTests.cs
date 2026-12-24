using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ArcticC.Tests;

public sealed class FreestandingProjectImageTests
{
    [Theory]
    [InlineData("system.bin", false, false)]
    [InlineData("system.bin", false, true)]
    [InlineData("system.elf", true, false)]
    [InlineData("system.elf", true, true)]
    public void BootImageExportCannotReplaceItsProjectStorage(string fileName, bool elf, bool storageExists)
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("arcticc.json", $$"""{"target":"freestanding","storage":"{{fileName}}","dependencies":{} }""");
        scratch.Write("main.arcticc", "print(42);");
        string storagePath = Path.Combine(scratch.Path, fileName);
        byte[]? original = storageExists ? "Existing guest data"u8.ToArray() : null;
        if (original is not null)
            File.WriteAllBytes(storagePath, original);

        var exception = Assert.Throws<NativeCompilationException>(() => FreestandingProjectImage.Build(scratch.Path, storagePath,
            gccPath: Path.Combine(scratch.Path, "missing-gcc"), overwriteExistingFile: storageExists,
            format: elf ? BootImageFormat.Elf : BootImageFormat.Multiboot));

        Assert.Contains("ArcticFS disk image", exception.Message, StringComparison.Ordinal);
        if (original is null)
            Assert.False(File.Exists(storagePath));
        else
            Assert.Equal(original, File.ReadAllBytes(storagePath));
    }

    [Fact]
    public void NewSystemCreatesTheDesignerTemplateWithoutReplacingAnExistingProject()
    {
        using var scratch = new ProjectDirectory();
        string destination = Path.Combine(scratch.Path, "Polarni sistem");
        var creation = Run("new-system", destination);
        Assert.True(creation.Code == 0, creation.Error);

        ProjectWorkspace project = ProjectWorkspace.Open(destination);
        Assert.True(project.IsFreestanding);
        Assert.Equal(Path.Combine(destination, "ui", "desktop.arcticui"), project.StartupSourcePath);
        Assert.True(File.Exists(Path.Combine(destination, "ui", "boot.arcticui")));
        Assert.True(File.Exists(Path.Combine(destination, "src", "sistem.arcticc")));
        Assert.True(File.Exists(Path.Combine(destination, "ui", "apps", "diagnostika", "diagnostika.arcticui")));

        string source = Path.Combine(destination, "src", "main.arcticc");
        File.WriteAllText(source, "izpisi(42);");
        Assert.Equal(2, Run("new-system", destination).Code);
        Assert.Equal("izpisi(42);", File.ReadAllText(source));
    }

    [Fact]
    public void DesktopApplicationLinksResolveFromTheirContainingLayoutAndRejectCycles()
    {
        using var scratch = new ProjectDirectory();
        string desktop = scratch.Write("desktop.arcticui", """
            <Window Role="Desktop" Title="Namizje">
                <StackPanel Role="Taskbar"><Button Role="Start" Text="Start" /></StackPanel>
                <StackPanel Role="StartMenu"><Button Text="Orodja" Open="apps/panel.arcticui" /></StackPanel>
            </Window>
            """);
        string panel = scratch.Write("apps/panel.arcticui", """
            <Window Title="Orodja"><StackPanel><Button Text="Besedilo" Open="note.arcticui" /></StackPanel></Window>
            """);
        string note = scratch.Write("apps/note.arcticui", """
            <Window Title="Besedilo"><TextBlock Text="Vnos" /></Window>
            """);
        Assert.Equal([panel, note], FreestandingVisualLayout.GetApplicationLayoutPaths(desktop));

        File.WriteAllText(note, """
            <Window Title="Besedilo"><Button Text="Cikel" Open="panel.arcticui" /></Window>
            """);
        NativeCompilationException error = Assert.Throws<NativeCompilationException>(() => FreestandingVisualLayout.GetApplicationLayoutPaths(desktop));
        Assert.Contains("cycle", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemCalculatorHandlesSignedInputAndRejectsInvalidArithmetic()
    {
        using var scratch = new ProjectDirectory();
        string destination = Path.Combine(scratch.Path, "ArcticOS");
        var creation = Run("new-system", destination);
        Assert.True(creation.Code == 0, creation.Error);
        string test = scratch.Write("ArcticOS/src/calculator-check.arcticc", """
            import "../ui/apps/racunalo/izracuni.arcticc" as r;
            vnos = r.stevka(r.pocisti(), 2);
            vnos = r.izberi(vnos, 1);
            vnos = r.stevka(vnos, 3);
            assert(r.rezultat(vnos) == 5);

            vnos = r.izberi(4, 2);
            vnos = r.predznak(vnos);
            vnos = r.stevka(vnos, 3);
            assert(vnos == -3);
            assert(r.rezultat(vnos) == 7);

            vnos = r.izberi(12, 4);
            vnos = r.stevka(vnos, 3);
            assert(r.rezultat(vnos) == 4);
            vnos = r.izberi(9, 4);
            vnos = r.stevka(vnos, 0);
            assert(r.rezultat(vnos) == 9);
            assert(r.rezultat(9) == 9);
            assert(r.stevka(9, 7) == 7);

            vnos = r.izberi(9, 4);
            vnos = r.stevka(vnos, 0);
            vnos = r.izberi(vnos, 1);
            assert(vnos == 9);
            vnos = r.stevka(vnos, 2);
            assert(r.rezultat(vnos) == 11);

            vnos = r.izberi(214748364, 3);
            vnos = r.stevka(vnos, 1);
            vnos = r.stevka(vnos, 0);
            vnos = r.rezultat(vnos);
            assert(vnos == 2147483640);
            vnos = r.izberi(vnos, 1);
            vnos = r.stevka(vnos, 7);
            vnos = r.rezultat(vnos);
            assert(vnos == 2147483647);
            vnos = r.izberi(vnos, 1);
            vnos = r.stevka(vnos, 1);
            assert(r.rezultat(vnos) == 2147483647);
            assert(r.stevka(2147483647, 3) == 3);
            """);

        var execution = Run("run", test);
        Assert.True(execution.Code == 0, execution.Error);
    }

    [WithBootCompiler]
    public void NewSystemTemplateBuildsBothImageFormatsViaTheCli()
    {
        using var scratch = new ProjectDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string destination = Path.Combine(scratch.Path, "Polarni sistem");
        var creation = Run("new-system", destination);
        Assert.True(creation.Code == 0, creation.Error);

        var rawBuild = Run("image", destination, "--gcc", gcc);
        Assert.True(rawBuild.Code == 0, rawBuild.Error);
        var elfBuild = Run("image", destination, "--format", "elf", "--gcc", gcc);
        Assert.True(elfBuild.Code == 0, elfBuild.Error);

        string rawPath = Path.Combine(destination, "Polarni sistem.bin");
        string elfPath = Path.Combine(destination, "Polarni sistem.elf");
        byte[] raw = File.ReadAllBytes(rawPath);
        byte[] elf = File.ReadAllBytes(elfPath);
        Assert.Equal(0x1BADB002u, ReadUInt32LittleEndian(raw));
        Assert.True(elf.AsSpan().StartsWith("\u007fELF"u8));

        BootImageInspection rawInfo = BootImageInspector.Inspect(rawPath);
        BootImageInspection elfInfo = BootImageInspector.Inspect(elfPath);
        Assert.Equal(BootImageFormat.Multiboot, rawInfo.Format);
        Assert.Equal(BootImageFormat.Elf, elfInfo.Format);
        Assert.Equal(rawInfo.EntryAddress, elfInfo.EntryAddress);
        Assert.Equal(Assert.Single(rawInfo.LoadSegments).PhysicalAddress, Assert.Single(elfInfo.LoadSegments).PhysicalAddress);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)), rawInfo.Sha256);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(elf)), elfInfo.Sha256);
    }

    [WithBootCompiler]
    public void HardwarePreviewBuildsASeparateMultibootFramebufferImage()
    {
        using var scratch = new ProjectDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string project = Path.Combine(scratch.Path, "Polarni sistem");
        var creation = Run("new-system", project);
        Assert.True(creation.Code == 0, creation.Error);

        var badFormat = Run("image", project, "--hardware-preview", "--format", "elf", "--gcc", gcc);
        Assert.Contains("requires the bin image format", badFormat.Error, StringComparison.Ordinal);
        var preview = Run("image", project, "--hardware-preview", "--gcc", gcc);
        Assert.True(preview.Code == 0, preview.Error);

        byte[] image = File.ReadAllBytes(Path.Combine(project, "Polarni sistem-hardware-preview.bin"));
        Assert.Equal(0x1BADB002u, ReadUInt32LittleEndian(image));
        uint flags = ReadUInt32LittleEndian(image.AsSpan(4));
        Assert.Equal(0x00010007u, flags);
        Assert.Equal(0u, unchecked(0x1BADB002u + flags + ReadUInt32LittleEndian(image.AsSpan(8))));
        Assert.Equal(0u, ReadUInt32LittleEndian(image.AsSpan(32)));
        Assert.Equal(1024u, ReadUInt32LittleEndian(image.AsSpan(36)));
        Assert.Equal(768u, ReadUInt32LittleEndian(image.AsSpan(40)));
        Assert.Equal(32u, ReadUInt32LittleEndian(image.AsSpan(44)));
        BootImageInspection inspection = BootImageInspector.Inspect(Path.Combine(project, "Polarni sistem-hardware-preview.bin"));
        Assert.Equal(flags, inspection.MultibootFlags);
        Assert.Equal(new BootImageFramebufferRequest(0, 1024, 768, 32), inspection.Framebuffer);
        Assert.False(File.Exists(Path.Combine(project, "Polarni sistem.bin")));
    }

    [WithBootCompiler]
    public void StandaloneTerminalLinksItsOwnInputAndStorageRuntime()
    {
        using var scratch = new ProjectDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string source = scratch.Write("main.arcticc", "izpisi(42);");
        string layout = scratch.Write("layout.arcticui", """<Window Terminal="true" />""");
        string image = Path.Combine(scratch.Path, "terminal.bin");

        var build = Run("compile", "--target", "freestanding", "--layout", layout, source, "-o", image, "--gcc", gcc);

        Assert.True(build.Code == 0, build.Error);
        Assert.Equal(0x1BADB002u, ReadUInt32LittleEndian(File.ReadAllBytes(image)));
    }

    [Fact]
    public void BuildRequiresFreestandingProjectAndUsesTheNestedEntryDiagnostic()
    {
        using var scratch = new ProjectDirectory();
        string manifest = scratch.Write("arcticc.json", """{"dependencies":{}}""");
        string source = scratch.Write("src/main.arcticc", "func broken() {");

        var hosted = Run("image", scratch.Path);
        Assert.Equal(2, hosted.Code);
        Assert.Contains("requires a freestanding project", hosted.Error);

        File.WriteAllText(manifest, """{"target":"freestanding","dependencies":{}}""");
        Assert.Equal(scratch.Path, Path.GetDirectoryName(FreestandingProjectImage.DefaultOutputPath(manifest)));
        Assert.Equal(".elf", Path.GetExtension(FreestandingProjectImage.DefaultOutputPath(manifest, BootImageFormat.Elf)));
        var freestanding = Run("image", manifest, "--format", "elf");
        Assert.Equal(1, freestanding.Code);
        Assert.Contains(source, freestanding.Error);
        Assert.False(File.Exists(FreestandingProjectImage.DefaultOutputPath(manifest, BootImageFormat.Elf)));
    }

    [Fact]
    public void FailedImageBuildNeverOverwritesAnExistingOutputOrLayout()
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("arcticc.json", """{"target":"freestanding","dependencies":{}}""");
        string layout = scratch.Write("layout.arcticui", "<Window />");
        string source = scratch.Write("main.arcticc", "izpisi(42);");
        string image = scratch.Write("old.bin", "existing image");

        var result = Run("image", scratch.Path, "-o", image);
        Assert.Equal(2, result.Code);
        Assert.Contains("already exists", result.Error);
        Assert.Equal("existing image", File.ReadAllText(image));

        Assert.Throws<NativeCompilationException>(() =>
            FreestandingProjectImage.Build(scratch.Path, layout, overwriteExistingFile: true));
        Assert.Equal("<Window />", File.ReadAllText(layout));

        File.WriteAllText(source, "func broken() {");
        Assert.Throws<LanguageException>(() =>
            FreestandingProjectImage.Build(scratch.Path, image, overwriteExistingFile: true));
        Assert.Equal("existing image", File.ReadAllText(image));
    }

    [WithBootCompiler]
    public void ElfContainsTheSameKernelInASingleLoadSegmentAndUsesItsEntryAddress()
    {
        using var scratch = new ProjectDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string manifest = scratch.Write("arcticc.json", """{"target":"freestanding","dependencies":{}}""");
        scratch.Write("main.arcticc", "izpisi(42);");

        string rawPath = Path.Combine(scratch.Path, "system.bin");
        string elfPath = Path.Combine(scratch.Path, "system.elf");
        Assert.Equal(0, Run("image", scratch.Path, "-o", rawPath, "--gcc", gcc).Code);
        Assert.Equal(0, Run("image", manifest, "--format", "elf", "-o", elfPath, "--gcc", gcc).Code);

        ReadOnlySpan<byte> raw = File.ReadAllBytes(rawPath);
        ReadOnlySpan<byte> elf = File.ReadAllBytes(elfPath);
        Assert.True(elf.StartsWith("\u007fELF\u0001\u0001\u0001"u8));
        Assert.Equal((ushort)2, ReadUInt16LittleEndian(elf[16..]));
        Assert.Equal((ushort)3, ReadUInt16LittleEndian(elf[18..]));
        Assert.Equal(ReadUInt32LittleEndian(raw[28..]), ReadUInt32LittleEndian(elf[24..]));
        Assert.Equal((ushort)1, ReadUInt16LittleEndian(elf[44..]));

        int programHeaderOffset = (int)ReadUInt32LittleEndian(elf[28..]);
        ReadOnlySpan<byte> segment = elf[programHeaderOffset..];
        Assert.Equal(1u, ReadUInt32LittleEndian(segment));
        Assert.Equal(0x100000u, ReadUInt32LittleEndian(segment[8..]));
        Assert.Equal(0x100000u, ReadUInt32LittleEndian(segment[12..]));
        Assert.Equal((uint)raw.Length, ReadUInt32LittleEndian(segment[16..]));
        Assert.Equal((uint)raw.Length, ReadUInt32LittleEndian(segment[20..]));

        int segmentOffset = (int)ReadUInt32LittleEndian(segment[4..]);
        Assert.InRange(segmentOffset, 84, 8192 - 12);
        Assert.Equal(0, segmentOffset % 4);
        ReadOnlySpan<byte> payload = elf[segmentOffset..];
        Assert.Equal(0x1BADB002u, ReadUInt32LittleEndian(payload));
        Assert.Equal(0u, ReadUInt32LittleEndian(payload[4..]));
        Assert.Equal(0u, unchecked(ReadUInt32LittleEndian(payload) + ReadUInt32LittleEndian(payload[8..])));
        Assert.True(raw[12..].SequenceEqual(payload[12..]));
    }

    private static (int Code, string Error) Run(params string[] args)
    {
        using var error = new StringWriter();
        int code = Program.Run(args, TextReader.Null, TextWriter.Null, error);
        return (code, error.ToString());
    }

    private sealed class ProjectDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-image-tests-");

        internal string Path => root.FullName;

        internal string Write(string relativePath, string content)
        {
            string path = System.IO.Path.GetFullPath(relativePath, Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => root.Delete(recursive: true);
    }

    private sealed class WithBootCompilerAttribute : FactAttribute
    {
        public WithBootCompilerAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")))
                Skip = "Set ARCTICC_TEST_GCC to a trusted GCC executable to run this test.";
        }
    }
}
