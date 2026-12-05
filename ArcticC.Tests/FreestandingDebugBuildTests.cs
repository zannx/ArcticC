using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class FreestandingDebugBuildTests
{
    [KernelToolsFact]
    public void KernelSymbolsCoverTheSameImageAndCaptureTheExactSources()
    {
        using var root = new TestDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var (main, library, output) = WriteProject(root.Path);
        FreestandingDebugPreview build = FreestandingProjectImage.BuildDebugPreview(root.Path, output, default, gcc);
        BootImageInspection image = BootImageInspector.Inspect(build.ImagePath);

        Assert.Equal(Path.Combine(output, "preview.bin"), build.ImagePath);
        Assert.Equal(Path.Combine(output, "preview.symbols.elf"), build.SymbolPath);
        Assert.Equal(Path.Combine(root.Path, "test-system.img"), build.StorageImagePath);
        Assert.False(File.Exists(build.StorageImagePath));
        Assert.Equal(image.EntryAddress, build.EntryAddress);
        Assert.Equal(image.Sha256, build.ImageSha256);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(build.SymbolPath))), build.SymbolSha256);
        Assert.Equal(main, build.SourcePath);
        Assert.Equal([main, library], build.Sources.Select(source => source.Path));
        string ordinary = FreestandingProjectImage.Build(root.Path, Path.Combine(output, "ordinary.bin"), gccPath: gcc);
        Assert.Equal(File.ReadAllBytes(ordinary), File.ReadAllBytes(build.ImagePath));
        foreach (FreestandingDebugSource source in build.Sources)
        {
            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source.Path))), source.Sha256);
            Assert.Equal(File.ReadAllText(source.Path), source.Text);
            Assert.Equal(File.ReadAllBytes(source.Path), source.Bytes.ToArray());
        }

        File.WriteAllText(main, "print(0);");
        Assert.Contains("KernelProbe", build.Sources[0].Text);

        string tampered = Path.Combine(output, "tampered.bin");
        byte[] imageBytes = File.ReadAllBytes(build.ImagePath);
        imageBytes[^1] ^= 0x7f;
        File.WriteAllBytes(tampered, imageBytes);
        var verifier = new FreestandingDebugBuild(build.SymbolPath);
        NativeCompilationException error = Assert.Throws<NativeCompilationException>(() =>
            verifier.VerifyArtifacts(tampered, build.SymbolPath, image.LoadSegments[0].VirtualAddress, image.EntryAddress));
        Assert.Contains("ELF code bytes", error.Message);
    }

    [KernelToolsFact(requireGdb: true)]
    public void GdbResolvesTheKernelProgramAndBothArcticCSourceFiles()
    {
        using var root = new TestDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string gdb = Environment.GetEnvironmentVariable("ARCTICC_TEST_GDB")!;
        var (_, _, output) = WriteProject(root.Path);
        FreestandingDebugPreview build = FreestandingProjectImage.BuildDebugPreview(root.Path, output, default, gcc);

        string report = RunGdb(gdb, build.SymbolPath,
            "info address boot_program", "info line *boot_program", "break main.arcticc:4", "break 'helper module.arcticc':2");
        Match symbol = Regex.Match(report, "Symbol \"boot_program\"[^\r\n]*0x([0-9a-f]+)");
        Assert.True(symbol.Success, report);
        BootImageLoadSegment segment = BootImageInspector.Inspect(build.ImagePath).LoadSegments[0];
        uint programAddress = Convert.ToUInt32(symbol.Groups[1].Value, 16);
        Assert.InRange(programAddress, segment.VirtualAddress, segment.VirtualAddress + segment.FileSize - 1);
        Assert.Contains("Line 7 of", report);
        Assert.Contains("main.arcticc, line 4", report);
        Assert.Contains("helper module.arcticc, line 2", report);
    }

    [KernelToolsFact(requireGdb: true)]
    public void KernelPanicEmitsARealInvalidOpcodeAtTheImportedSourceLine()
    {
        using var root = new TestDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string gdb = Environment.GetEnvironmentVariable("ARCTICC_TEST_GDB")!;
        File.WriteAllText(Path.Combine(root.Path, "arcticc.json"), """{"target":"freestanding","dependencies":{}}""");
        File.WriteAllText(Path.Combine(root.Path, "main.arcticc"), """
            import "panic module.arcticc" as probe;
            probe.KernelProbe();
            """);
        string importedPath = Path.Combine(root.Path, "panic module.arcticc");
        File.WriteAllText(importedPath, """
            import "std:log" as logger;
            export func KernelProbe() {
                logger.info("boot", "ready");
                logger.warn("kernel", "check");
                logger.panic(
                    "kernel", "fault");
            }
            """, Encoding.Unicode);
        string output = Directory.CreateDirectory(Path.Combine(root.Path, "symbols")).FullName;

        FreestandingDebugPreview build = FreestandingProjectImage.BuildDebugPreview(root.Path, output, default, gcc);
        string line = RunGdb(gdb, build.SymbolPath, "info line 'panic module.arcticc':5");
        Match start = Regex.Match(line, @"starts at address (0x[0-9a-f]+)");
        Assert.True(start.Success, line);
        string instructions = RunGdb(gdb, build.SymbolPath, $"x/24i {start.Groups[1].Value}");
        string address = Assert.Single(Regex.Matches(instructions, @"(0x[0-9a-f]+)\s+<[^>]+>:\s+ud2\b")).Groups[1].Value;
        string source = RunGdb(gdb, build.SymbolPath, $"info line *{address}");
        Assert.Contains("Line 5 of", source);
        Assert.Contains("panic module.arcticc", source);
        Assert.Equal(File.ReadAllBytes(importedPath), Assert.Single(build.Sources, item => item.Path == importedPath).Bytes.ToArray());
        byte[] image = File.ReadAllBytes(build.ImagePath);
        Assert.True(image.AsSpan().IndexOf("ACLOG1 "u8) >= 0);
        Assert.True(image.AsSpan().IndexOf("ACFAULT1 "u8) >= 0);
    }

    [Fact]
    public void KernelPanicCannotBeImportedByAnIsolatedProcess()
    {
        var source = Parser.Parse(Lexer.Tokenize("""
            import "std:log";
            log.panic("kernel", "fault");
            """));
        var error = Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(source));
        Assert.Contains("std:log", error.Message);
        Assert.Contains("unavailable to processes", error.Message);
    }

    [Fact]
    public void StorageCannotBeAnOutputInTheDebugWorkspace()
    {
        using var root = new TestDirectory();
        var (_, _, output) = WriteProject(root.Path, "symbols/preview.symbols.elf");
        string stored = Path.Combine(output, "preview.symbols.elf");
        File.WriteAllText(stored, "Guest data");

        var error = Assert.Throws<NativeCompilationException>(() => FreestandingProjectImage.BuildDebugPreview(root.Path,
            output, default, Path.Combine(output, "missing-gcc")));
        Assert.Contains("ArcticFS disk image", error.Message);
        Assert.Equal("Guest data", File.ReadAllText(stored));
        Assert.False(File.Exists(Path.Combine(output, "preview.bin")));
    }

    private static (string Main, string Library, string Output) WriteProject(string root, string storage = "test-system.img")
    {
        string main = Path.Combine(root, "main.arcticc");
        string library = Path.Combine(root, "helper module.arcticc");
        string output = Directory.CreateDirectory(Path.Combine(root, "symbols")).FullName;
        File.WriteAllText(Path.Combine(root, "arcticc.json"), $$"""{"target":"freestanding","storage":"{{storage}}","dependencies":{} }""");
        File.WriteAllText(main, """
            import "helper module.arcticc" as helper;

            func KernelProbe(value) {
                next = helper.More(value);
                return next + 1;
            }
            print(KernelProbe(40));
            """, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.WriteAllText(library, """
            export func More(value) {
                return value + 1;
            }
            """);
        return (main, library, output);
    }

    private static string RunGdb(string gdb, string symbols, params string[] commands)
    {
        var info = new ProcessStartInfo(gdb)
        {
            WorkingDirectory = Path.GetDirectoryName(symbols)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["PATH"] = Path.GetDirectoryName(gdb) + Path.PathSeparator + info.Environment["PATH"];
        info.ArgumentList.Add("--nx");
        info.ArgumentList.Add("--batch");
        info.ArgumentList.Add(symbols);
        foreach (string command in commands)
        {
            info.ArgumentList.Add("-ex");
            info.ArgumentList.Add(command);
        }

        using Process process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000))
        {
            process.Kill();
            Assert.Fail("GDB did not respond within 10 seconds.");
        }
        string report = output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, report);
        return report;
    }

    private sealed class KernelToolsFactAttribute : FactAttribute
    {
        public KernelToolsFactAttribute(bool requireGdb = false)
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ||
                requireGdb && !File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GDB")))
                Skip = "Set ARCTICC_TEST_GCC and, for the line mapping check, ARCTICC_TEST_GDB.";
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-symbols-");
        internal string Path => root.FullName;

        public void Dispose()
        {
            foreach (DirectoryInfo child in root.EnumerateDirectories())
            {
                foreach (FileInfo file in child.EnumerateFiles())
                    file.Delete();
                child.Delete();
            }
            foreach (FileInfo file in root.EnumerateFiles())
                file.Delete();
            root.Delete();
        }
    }
}
