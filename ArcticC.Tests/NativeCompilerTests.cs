using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    [Theory]
    [InlineData("arm32")]
    [InlineData("riscv32")]
    [InlineData("--debug")]
    public void CompileRejectsInvalidArchitecture(string argument)
    {
        var result = Compile("example.arcticc", "--arch", argument);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("anycpu, x86, x64, arm64 or riscv64", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("x86")]
    [InlineData("arm64")]
    [InlineData("riscv64")]
    public void FreestandingCompileRejectsAnExplicitArchitecture(string architecture)
    {
        var result = Compile("example.arcticc", "--target", "freestanding", "--arch", architecture);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--arch is only supported for the native target", result.Error, StringComparison.Ordinal);
    }

    [WithTestGcc]
    public void LinuxCrossTargetsRejectAnExplicitX86ToolchainBeforePublication()
    {
        if (RuntimeInformation.OSArchitecture is not (Architecture.X86 or Architecture.X64))
            return;
        using var scratch = new ScratchDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string source = scratch.Write("example.arcticc", "print(42);");
        foreach (string target in new[] { "arm64", "riscv64" })
        {
            string path = Path.Combine(scratch.Path, target);
            var result = Compile(source, "--arch", target, "--gcc", gcc, "-o", path);
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains($"No {target} Linux GCC", result.Error);
            Assert.False(File.Exists(path));
        }
    }

    [WithTestGcc]
    public void FreestandingTextApplicationsSupplyEditContextsWithAnInputFreeMainLayout()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("main.arcticc", """
            func Shrani(vnos) { return vnos; }
            """);
        string main = scratch.Write("layout.arcticui", """<Window Title="Nastavitve" />""");
        string desktop = scratch.Write("desktop.arcticui", """
            <Window Role="Desktop">
              <StackPanel Role="Taskbar"><Button Role="Start" Text="Start" /></StackPanel>
              <StackPanel Role="StartMenu">
                <Button Role="Settings" Text="Nastavitve" />
                <Button Text="Beležka" Open="notes.arcticui" />
                <Button Text="Dnevnik" Open="log.arcticui" />
              </StackPanel>
            </Window>
            """);
        const string inputLayout = """
            <Window Title="Urejevalnik">
              <TextBox Label="Vnos" />
              <TextBlock Text="{result}" />
              <Button Text="Shrani" Click="Shrani" />
            </Window>
            """;
        scratch.Write("notes.arcticui", inputLayout);
        scratch.Write("log.arcticui", inputLayout);
        string binary = Path.Combine(scratch.Path, "test-input.bin");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        NativeCompiler.Compile(source, binary, gcc, CompilationTarget.Freestanding, layoutPath: main,
            desktopLayoutPath: desktop);

        string image = Encoding.UTF8.GetString(File.ReadAllBytes(binary));
        Assert.Contains("GUI app opened: notes.arcticui", image, StringComparison.Ordinal);
        Assert.Contains("GUI app opened: log.arcticui", image, StringComparison.Ordinal);
        Assert.Contains("GUI app handler must return text", image, StringComparison.Ordinal);
    }

    [WithTestGcc]
    public async Task ExplicitArchitectureMatchesTheNativeExecutable()
    {
        if (RuntimeInformation.OSArchitecture is Architecture.X86 or Architecture.X64)
        {
            string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
            bool x64 = RuntimeInformation.OSArchitecture == Architecture.X64;
            await AssertNativeArchitecture(gcc, x64);
        }

        if (Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC_X86") is { Length: > 0 } x86Gcc)
            await AssertNativeArchitecture(x86Gcc, x64: false);
    }

    private static async Task AssertNativeArchitecture(string gcc, bool x64)
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("example.arcticc", """izpisi("hello");""");
        string binary = Path.Combine(scratch.Path, OperatingSystem.IsWindows() ? "architecture.exe" : "architecture");

        var result = Compile(source, "--gcc", gcc, "--arch", x64 ? "x64" : "x86", "-o", binary);

        Assert.True(result.ExitCode == 0, result.Error);
        if (OperatingSystem.IsWindows())
        {
            using var pe = new PEReader(File.OpenRead(binary));
            Assert.Equal(x64 ? Machine.Amd64 : Machine.I386, pe.PEHeaders.CoffHeader.Machine);
        }
        else
        {
            byte[] header = File.ReadAllBytes(binary);
            Assert.Equal((byte)(x64 ? 2 : 1), header[4]);
            Assert.Equal((ushort)(x64 ? 62 : 3), BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(18)));
        }

        var execution = await RunNative(binary, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Equal("hello", execution.Output);
    }

    [Fact]
    public void CompileRefusesAnExistingOutputAndPreservesIt()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("example.arcticc", """izpisi("hello");""");
        string target = scratch.Write("existing.exe", "keep this file");

        var result = Compile(source, "-o", target);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("output already exists", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("keep this file", File.ReadAllText(target));
        Assert.Equal("""izpisi("hello");""", File.ReadAllText(source));
        Assert.Equal(2, Directory.GetFiles(scratch.Path).Length);
    }

    [WithTestGcc]
    public async Task ApprovedReplacementKeepsTheLastSuccessfulBuild()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("example.arcticc", """izpisi("rebuilt");""");
        string target = scratch.Write("existing.exe", "previous artifact");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        NativeCompiler.Compile(source, target, gcc, CompilationTarget.Native, overwriteExistingFile: true);
        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Equal("rebuilt", execution.Output);
        byte[] binary = File.ReadAllBytes(target);

        File.WriteAllText(source, "value = 1");
        Assert.Throws<LanguageException>(() =>
            NativeCompiler.Compile(source, target, gcc, CompilationTarget.Native, overwriteExistingFile: true));
        Assert.Equal(binary, File.ReadAllBytes(target));
        Assert.Equal(2, Directory.GetFiles(scratch.Path).Length);
    }

    [Fact]
    public void SyntaxErrorDoesNotCreateAnExecutable()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("broken.arcticc", "value = 1");
        string target = System.IO.Path.Combine(scratch.Path, "broken.exe");

        var result = Compile(source, "-o", target);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Expected ';'", result.Error, StringComparison.Ordinal);
        Assert.Contains($"{source}:1:10:", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void CompilerFailureDoesNotCreateAnExecutable()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("example.arcticc", """izpisi("hello");""");
        string target = System.IO.Path.Combine(scratch.Path, "example.exe");
        string missingGcc = System.IO.Path.Combine(scratch.Path, "missing-gcc.exe");

        var result = Compile(source, "-o", target, "--gcc", missingGcc);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("GCC was not found", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [WithDebugTools]
    public async Task DebugBuildMapsImportedSourceAndKeepsUnusedArgumentsVisible()
    {
        using var scratch = new ScratchDirectory();
        const string module = "debug module.arcticc";
        scratch.Write(module, """
            export func konstanta(parameter) {
                return 17;
            }
            """);
        string source = scratch.Write("example.arcticc", """
            import "debug module.arcticc" as modul;
            izpisi(modul.konstanta(123));
            """);
        string target = System.IO.Path.Combine(scratch.Path, "example.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string gdb = Environment.GetEnvironmentVariable("ARCTICC_TEST_GDB")!;

        var compilation = Compile("--debug", "--gcc", gcc, source, "-o", target);
        Assert.Equal(0, compilation.ExitCode);

        string input = """
            -gdb-set mi-async off
            -break-insert --source "debug module.arcticc" --line 2
            -exec-run
            1-data-evaluate-expression "scope->variables[0].value.as.integer"
            -exec-continue
            -gdb-exit

            """;
        var session = await RunNative(gdb, scratch.Path, input,
            "--nx", "--quiet", "--interpreter=mi2", System.IO.Path.GetFileName(target));
        Assert.Equal(0, session.ExitCode);
        Assert.Contains("*stopped,reason=\"breakpoint-hit\"", session.Output, StringComparison.Ordinal);
        Assert.Contains("1^done,value=\"123\"", session.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""vrednost = 1.5;""")]
    [InlineData("""import "std:net";""")]
    [InlineData("""vrednosti = [1, 2, 3];""")]
    public void FreestandingRejectsFeaturesOutsideTheKernelSubset(string program)
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("unsupported.arcticc", program);
        string target = System.IO.Path.Combine(scratch.Path, "unsupported.bin");

        var result = Compile(source, "--target", "freestanding", "-o", target);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{source}:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains("freestanding", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void FreestandingDoesNotOverwriteAnExistingImage()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("example.arcticc", """izpisi("Zivjo");""");
        string image = scratch.Write("example.bin", "keep this image");

        var result = Compile("--target", "freestanding", source);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("output already exists", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("keep this image", File.ReadAllText(image));
        Assert.Equal(2, Directory.GetFiles(scratch.Path).Length);
    }

    [WithTestGcc]
    public void FreestandingBuildsAValidMultibootHeader()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("hello world.arcticc", """print("Zivjo", "iz ArcticC", true);""");
        string imagePath = System.IO.Path.ChangeExtension(source, ".bin");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--target", "freestanding", "--gcc", gcc, source);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);
        byte[] image = File.ReadAllBytes(imagePath);
        Assert.True(image.Length > 32);
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(image);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(4));
        uint checksum = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(8));
        uint loadAddress = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(16));
        uint entryAddress = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(28));
        Assert.Equal(0x1BADB002u, magic);
        Assert.Equal(0x10000u, flags);
        Assert.Equal(0u, unchecked(magic + flags + checksum));
        Assert.Equal(0x100000u, loadAddress);
        Assert.InRange(entryAddress, loadAddress + 32, loadAddress + (uint)image.Length - 1);
    }

    [WithTestGcc]
    public void FreestandingApplicationPackagesSupportBothPrintNames()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("printing.arcticc", """print("English output", 2, null); izpisi("Slovenski izpis", true);""");
        string packagePath = Path.Combine(scratch.Path, "printing.acapp");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        using var error = new StringWriter();

        int exitCode = Program.Run(["app", "build", source, "-o", packagePath, "--gcc", gcc],
            TextReader.Null, TextWriter.Null, error);

        Assert.True(exitCode == 0, error.ToString());
        ReadOnlySpan<byte> package = ProcessPackage.Read(packagePath);
        Assert.True(package.IndexOf("English output"u8) >= 0);
        Assert.True(package.IndexOf("Slovenski izpis"u8) >= 0);
    }

    [Theory]
    [InlineData("print")]
    [InlineData("izpisi")]
    public void FreestandingPrintStillRequiresAnArgument(string name)
    {
        IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize($"{name}();"));

        LanguageException kernelError = Assert.Throws<LanguageException>(() => FreestandingEmitter.Emit(program));
        LanguageException applicationError = Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(program));

        Assert.Contains($"function '{name}' expects 1 argument(s), got 0.", kernelError.Message, StringComparison.Ordinal);
        Assert.Equal(kernelError.Message, applicationError.Message);
    }

    [Theory]
    [InlineData("readChar", "")]
    [InlineData("preberiZnak", "")]
    [InlineData("printMemoryMap", "")]
    [InlineData("izpisiPomnilnik", "")]
    [InlineData("allocateMemory", "1")]
    [InlineData("dodeliPomnilnik", "1")]
    [InlineData("ticks", "")]
    [InlineData("utripi", "")]
    public void KernelAliasesRemainUnavailableToFreestandingApplications(string name, string arguments)
    {
        IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize($"{name}({arguments});"));

        LanguageException error = Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(program));

        Assert.Contains($"function '{name}' is not available", error.Message, StringComparison.Ordinal);
    }

    [WithBootTools]
    public async Task FreestandingBootsInQemuWithNoDisks()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("greeting.arcticc", """
            func argument(value) {
                print("<");
                print(value);
                print(">");
                return value;
            }
            result = print("Zivjo", argument(1), argument(2), true, null);
            izpisi("|", result, "iz ArcticC\n");
            """);
        string image = System.IO.Path.ChangeExtension(source, ".bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = CreateDisklessQemuStartInfo(qemu, image, serialConsole: false);

        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
            Assert.Equal("<1><2>Zivjo,1,2,true,|,,iz ArcticC\n", (await stdout).ReplaceLineEndings("\n"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithBootTools]
    public async Task FreestandingRunsIntegerLanguageSubsetInQemuWithNoDisks()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("language.arcticc", """
            sled = 0;

            func oznaci(oznaka, vrednost) {
                sled = sled * 10 + oznaka;
                return vrednost;
            }

            func sestej(levo, desno) { return levo + desno; }
            func neKlici() { sled = 99; return true; }

            func izracunaj(meja) {
                vsota = 0;
                for (indeks = 0; indeks < meja; indeks = indeks + 1) {
                    if (indeks == 1) { continue; }
                    if (indeks == 4) { break; }
                    vsota = vsota + indeks;
                }
                korak = 0;
                while (true) {
                    korak = korak + 1;
                    if (korak == 2) { continue; }
                    vsota = vsota + korak;
                    if (korak == 4) { break; }
                }
                return vsota;
            }

            rezultat = izracunaj(5);
            par = sestej(oznaci(1, 3), oznaci(2, 4));
            kratkiIn = false and neKlici();
            kratkiAli = true or neKlici();
            prazno = "" == "";
            izpisi("rezultat=");
            izpisi(rezultat);
            izpisi(";par=");
            izpisi(par);
            izpisi(";sled=");
            izpisi(sled);
            izpisi(";logic=");
            izpisi(kratkiIn);
            izpisi(",");
            izpisi(kratkiAli);
            izpisi(";empty=");
            izpisi(prazno);
            izpisi("\n");
            """);
        string image = System.IO.Path.Combine(scratch.Path, "language.bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source, "-o", image);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = CreateDisklessQemuStartInfo(qemu, image, serialConsole: false);
        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
            Assert.Equal(
                "rezultat=13;par=7;sled=12;logic=false,true;empty=true\n",
                (await stdout).ReplaceLineEndings("\n"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithBootTools]
    public async Task FreestandingMemoryMapAndAllocatorTrackGuestRamInQemu()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("memory.arcticc", """
            izpisiPomnilnik();
            prvi = dodeliPomnilnik(17);
            drugi = dodeliPomnilnik(32);
            prevelik = dodeliPomnilnik(2147483647);
            veljavno = dodeliPomnilnik(0) == null and dodeliPomnilnik(-1) == null and prevelik == null;
            velik = dodeliPomnilnik(40 * 1024 * 1024);

            konec = drugi + 32;
            brezPrekrivanja = prvi + 17 <= drugi;
            if (velik != null) {
                brezPrekrivanja = brezPrekrivanja and konec <= velik;
                konec = velik + 40 * 1024 * 1024;
            }

            velikost = 1024 * 1024;
            while (velikost >= 16 and brezPrekrivanja) {
                blok = dodeliPomnilnik(velikost);
                while (blok != null) {
                    if (blok < konec) {
                        brezPrekrivanja = false;
                        break;
                    }
                    konec = blok + velikost;
                    blok = dodeliPomnilnik(velikost);
                }
                velikost = velikost / 2;
            }

            izpisi("first=");
            izpisi(prvi);
            izpisi("\nsecond=");
            izpisi(drugi);
            izpisi("\nlast-end=");
            izpisi(konec);
            izpisi("\nvalid-sizes=");
            izpisi(veljavno);
            izpisi("\nno-overlap=");
            izpisi(brezPrekrivanja);
            izpisi("\nfits-40-mib=");
            izpisi(velik != null);
            izpisi("\nexhausted=");
            izpisi(dodeliPomnilnik(1) == null);
            izpisi("\n");
            """);
        string image = Path.ChangeExtension(source, ".bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        const ulong MiB = 1024 * 1024;
        foreach (int memoryMiB in new[] { 32, 64 })
        {
            string output = await ReadDisklessKernelSerialOutputAsync(qemu, image, memoryMiB);
            IReadOnlyList<BootMemoryRange> ranges = ReadBootMemoryRanges(output);
            ulong ramTop = ranges.Where(range => range.Available).Max(range => range.End);
            Assert.InRange(ramTop, ((ulong)memoryMiB - 1) * MiB, (ulong)memoryMiB * MiB);
            Assert.Equal(memoryMiB == 64 ? "true" : "false", ReadSerialValue(output, "fits-40-mib="));
            Assert.Equal("true", ReadSerialValue(output, "valid-sizes="));
            Assert.Equal("true", ReadSerialValue(output, "no-overlap="));
            Assert.Equal("true", ReadSerialValue(output, "exhausted="));
            ulong first = ReadSerialUnsigned(output, "first=");
            ulong second = ReadSerialUnsigned(output, "second=");
            ulong lastEnd = ReadSerialUnsigned(output, "last-end=");
            Assert.Equal(0ul, first % 16);
            Assert.Equal(0ul, second % 16);
            Assert.True(first + 17 <= second && second + 32 <= lastEnd);
            AssertUsableMemory(ranges, first, lastEnd);
        }
    }

    [WithBootTools]
    public async Task FreestandingKernelAliasesShareSerialMemoryAndTimerInQemuWithNoDisks()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("kernel-aliases.arcticc", """
            printMemoryMap();
            izpisiPomnilnik();
            first = allocateMemory(17);
            second = dodeliPomnilnik(32);
            print("first="); print(first); print("\nsecond="); print(second); print("\n");
            before = ticks();
            print("first-byte> ");
            left = readChar();
            print("second-byte> ");
            right = preberiZnak();
            after = utripi();
            print("input="); print(left); print(right); print("\n");
            print("elapsed="); print(after - before); print("\n");
            """);
        string image = Path.ChangeExtension(source, ".bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        using var process = Process.Start(CreateDisklessQemuStartInfo(qemu, image, serialConsole: true, memoryMiB: 32))!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            string prelude = (await ReadUntilAsync(process.StandardOutput, "first-byte> ", timeout.Token)).ReplaceLineEndings("\n");
            const string mapHeader = "Memory map (end exclusive):";
            string[] maps = prelude.Split(mapHeader, StringSplitOptions.None);
            Assert.Equal(3, maps.Length);
            int allocations = maps[2].IndexOf("first=", StringComparison.Ordinal);
            Assert.True(allocations > 0);
            Assert.Equal(maps[1], maps[2][..allocations]);
            IReadOnlyList<BootMemoryRange> ranges = ReadBootMemoryRanges(mapHeader + maps[1]);
            ulong first = ReadSerialUnsigned(prelude, "first=");
            ulong second = ReadSerialUnsigned(prelude, "second=");
            Assert.Equal(0ul, first % 16);
            Assert.Equal(0ul, second % 16);
            Assert.True(first + 17 <= second);
            AssertUsableMemory(ranges, first, second + 32);

            await process.StandardInput.WriteAsync("A".AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            await ReadUntilAsync(process.StandardOutput, "second-byte> ", timeout.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            await process.StandardInput.WriteAsync("z".AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            string ending = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            Assert.Equal("Az", ReadSerialValue(ending, "input="));
            Assert.True(ReadSerialUnsigned(ending, "elapsed=") >= 3, ending);
            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithBootTools]
    public async Task FreestandingConsoleExchangesSerialCommandsInQemuWithNoDisks()
    {
        using var scratch = new ScratchDirectory();
        string source = Path.Combine(AppContext.BaseDirectory, "Examples", "freestanding-console.arcticc");
        string image = System.IO.Path.Combine(scratch.Path, "freestanding-console.bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source, "-o", image);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = CreateDisklessQemuStartInfo(qemu, image, serialConsole: true);
        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            string greeting = await ReadUntilAsync(process.StandardOutput, "arcticc> ", timeout.Token);
            Assert.Contains("ArcticC jedro\n", greeting.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains(
                "Vpisi help za seznam ukazov.\n",
                greeting.ReplaceLineEndings("\n"),
                StringComparison.Ordinal);

            string unknown = await SendConsoleCommandAsync(process, "neznano\r\n", timeout.Token);
            Assert.Contains("Neznan ukaz.", unknown, StringComparison.Ordinal);

            string ping = await SendConsoleCommandAsync(process, "ping\n", timeout.Token);
            Assert.Contains("pong", ping, StringComparison.Ordinal);

            string help = await SendConsoleCommandAsync(process, "help\n", timeout.Token);
            Assert.Contains("Ukazi: help, ping, mem, alok, tick, quit", help, StringComparison.Ordinal);

            string memory = await SendConsoleCommandAsync(process, "mem\n", timeout.Token);
            IReadOnlyList<BootMemoryRange> ranges = ReadBootMemoryRanges(memory);
            string firstAllocation = await SendConsoleCommandAsync(process, "alok\n", timeout.Token);
            string secondAllocation = await SendConsoleCommandAsync(process, "alok\n", timeout.Token);
            ulong firstAddress = ReadAllocationAddress(firstAllocation);
            ulong secondAddress = ReadAllocationAddress(secondAllocation);
            Assert.True(firstAddress + 4096 <= secondAddress);
            AssertUsableMemory(ranges, firstAddress, firstAddress + 4096);
            AssertUsableMemory(ranges, secondAddress, secondAddress + 4096);

            string firstTick = await SendConsoleCommandAsync(process, "tick\n", timeout.Token);
            // While the guest polls the UART for input, timer IRQs must continue advancing the count.
            await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            string secondTick = await SendConsoleCommandAsync(process, "tick\n", timeout.Token);
            Assert.True(
                ReadSerialUnsigned(secondTick, "Utripi: ") >= ReadSerialUnsigned(firstTick, "Utripi: ") + 3,
                $"The guest clock did not advance while waiting for input. {firstTick} {secondTick}");

            await process.StandardInput.WriteAsync("quit\n".AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            string ending = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            Assert.Contains("Konec.", ending, StringComparison.Ordinal);
            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithTestGcc]
    public async Task CompilesAndRunsAnIsolatedNativeProgram()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("native program.arcticc", """
            import "std:math";

            func compute(scale) {
                total = 0;
                func add(index) { total = total + clamp(index, 0, 3) * scale; }
                func print(value, offset) { return value + offset; }
                for (i = 0; i < 5; i = i + 1) {
                    switch (i) {
                        case 1: continue;
                        case 4: break;
                        default:
                    }
                    add(i);
                }
                return print(total, 0);
            }

            if (false and missing()) { izpisi("wrong"); }
            if (true or missing()) { print("native:\n"); }
            print(compute(2));
            izpisi("\0");
            print(" quote: \"");
            """);
        string target = System.IO.Path.Combine(scratch.Path, "native program.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.StartsWith("Compiled: ", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("native:\n", result.Output, StringComparison.Ordinal);
        Assert.True(File.Exists(target));

        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("native:\n16\0 quote: \"", execution.Output);
    }

    [WithTestGcc]
    public async Task NativePrintJoinsEvaluatedArgumentsWithCommas()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("print.arcticc", """
            count = 0;
            func next() {
                count = count + 1;
                print("[", count, "]");
                return count;
            }

            result = print("Hello", next(), next(), null, false);
            izpisi("|", "", 4.5);
            if (result == null) { print(" OK"); }
            """);
        string target = Path.Combine(scratch.Path, "print.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("[,1,][,2,]Hello,1,2,,false|,,4.5 OK", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeBinaryOperatorsPreserveArithmeticAndErrors()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("operators.arcticc", """
            arguments = args();
            if (len(arguments) != 0) {
                if (arguments[0] == "/") { izpisi(1 / 0); }
                else { izpisi(1 % 0); }
            }
            izpisi(-8.5 % 3);
            izpisi(("-.5" / 0.25) == -2);
            izpisi(true xor false);
            """);
        string target = Path.Combine(scratch.Path, "operators.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var compilation = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(compilation.Error);
        Assert.Equal(0, compilation.ExitCode);

        var success = await RunNative(target, scratch.Path);
        Assert.Equal(0, success.ExitCode);
        Assert.Empty(success.Error);
        Assert.Equal("-2.5truetrue", success.Output);

        var division = await RunNative(target, scratch.Path, null, "/");
        Assert.Equal(1, division.ExitCode);
        Assert.Contains("Cannot divide by zero.", division.Error, StringComparison.Ordinal);

        var remainder = await RunNative(target, scratch.Path, null, "%");
        Assert.Equal(1, remainder.ExitCode);
        Assert.Contains("Cannot take the remainder with a zero divisor.", remainder.Error, StringComparison.Ordinal);
    }

    [WithTestGcc]
    public async Task NativeIndexedVariablesAndIntegerOperationsPreserveDynamicValues()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("dynamic-integers.arcticc", """
            state = "global";
            func exercise(state) {
                func read() {
                    if (false) { state = 0; }
                    return state;
                }
                func update(value) { state = value; return state; }

                assert(read() == 7);
                assert(update("changed") == "changed");
                assert(read() == "changed");
                assert(update(false) == false);
                assert(read() == false);
                assert(update(null) == null);
                assert(read() == null);
                assert(update(3) == 3);
                return state + 1;
            }
            assert(exercise(7) == 4);
            assert(state == "global");

            largest = 2147483647;
            smallest = -largest - 1;
            assert(largest + 1 == 2147483648);
            assert(smallest - 1 == -2147483649);
            assert(largest * 2 == 4294967294);
            assert(smallest % -1 == 0);
            assert(-8 % 3 == -2);
            assert(2 + 0.5 == 2.5);
            assert("10.5" - 2 == 8.5);
            assert(7 / 2 == 3.5);

            items = [17, 24];
            assert(items[1] == 24);
            assert(items[-(1 - 1)] == 17);
            entries = dict();
            entries["key" + 2] = "value";
            assert(entries["key" + (8 / 4)] == "value");
            izpisi("ok\n");
            """);
        string target = Path.Combine(scratch.Path, "dynamic-integers.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var compilation = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(compilation.Error);
        Assert.Equal(0, compilation.ExitCode);

        var execution = await RunNative(target, scratch.Path);
        Assert.Empty(execution.Error);
        Assert.Equal(0, execution.ExitCode);
        Assert.Equal("ok\n", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeFusedWhileLoopsPreserveDynamicValuesAndPartialIterations()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("integer-loops.arcticc", """
            func sum(limit) {
                i = 0;
                total = 0;
                while (i < limit) {
                    total = total + i % 7;
                    i = i + 1;
                }
                return total;
            }

            func overflow() {
                i = 0;
                value = 2147483645;
                checksum = 0;
                while (i < 5) {
                    i = i + 1;
                    value = value + 1;
                    checksum = checksum + i;
                }
                assert(i == 5);
                assert(value == 2147483650);
                return checksum;
            }

            func remainderFailure() {
                i = 0;
                divisor = 2;
                total = 0;
                while (i < 3) {
                    divisor = divisor - 1;
                    total = total + i % divisor;
                    i = i + 1;
                }
            }

            if (len(args()) != 0) { remainderFailure(); }
            assert(sum(10) == 24);
            assert(sum(2.5) == 3);
            assert(sum("5") == 10);
            assert(overflow() == 15);
            izpisi("ok\n");
            """);
        string target = Path.Combine(scratch.Path, "integer-loops.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var compilation = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(compilation.Error);
        Assert.Equal(0, compilation.ExitCode);

        var success = await RunNative(target, scratch.Path);
        Assert.Empty(success.Error);
        Assert.Equal(0, success.ExitCode);
        Assert.Equal("ok\n", success.Output);

        var failure = await RunNative(target, scratch.Path, null, "zero");
        Assert.Equal(1, failure.ExitCode);
        Assert.Empty(failure.Output);
        Assert.Contains("Cannot take the remainder with a zero divisor.", failure.Error, StringComparison.Ordinal);
    }

    [WithTestGcc]
    public async Task CompilesAndRunsLanguageFeaturesExample()
    {
        using var scratch = new ScratchDirectory();
        string source = Path.Combine(AppContext.BaseDirectory, "Examples", "language-features.arcticc");
        string target = Path.Combine(scratch.Path, "language-features.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("Tocki: 2\nA: 1, 5\nB: 7, 3\n", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeBuildResolvesProjectDependenciesAndRunsAssertions()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("arcticc.json", """{"dependencies":{"helper":"helper.arcticc"}}""");
        scratch.Write("helper.arcticc", "func answer() { return 42; }");
        string source = scratch.Write("main.arcticc", """
            import "dep:helper" as helper;
            assert(len(args()) == 0);
            izpisi(helper.answer());
            """);
        string target = Path.Combine(scratch.Path, "project.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var success = await RunNative(target, scratch.Path);
        Assert.Equal(0, success.ExitCode);
        Assert.Empty(success.Error);
        Assert.Equal("42", success.Output);

        var failure = await RunNative(target, scratch.Path, null, "unexpected");
        Assert.Equal(1, failure.ExitCode);
        Assert.Empty(failure.Output);
        Assert.Contains("Assertion failed", failure.Error, StringComparison.Ordinal);
    }

    [WithTestGcc]
    public async Task NativeReadLineAndPreberiFlushThePromptAndShareUtf8InputThroughEof()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("input.arcticc", """
            izpisi("Vnos: ");
            first = readLine();
            blank = preberi();
            last = readLine();
            eof = readLine();
            izpisi(first + "|" + blank + "|" + last + "|" + (eof == null));
            """);
        string target = Path.Combine(scratch.Path, "input.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = CreateNativeStartInfo(target, scratch.Path, redirectStandardInput: true);
        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            const string expectedPrompt = "Vnos: ";
            var prompt = new char[expectedPrompt.Length];
            int offset = 0;
            while (offset < prompt.Length)
            {
                int read = await process.StandardOutput.ReadAsync(
                    prompt.AsMemory(offset),
                    timeout.Token);
                Assert.NotEqual(0, read);
                offset += read;
            }

            Assert.Equal(expectedPrompt, new string(prompt));

            await process.StandardInput.WriteAsync("Ž\r\n\nzadnji\r");
            await process.StandardInput.FlushAsync(timeout.Token);
            process.StandardInput.Close();

            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            Assert.Equal(0, process.ExitCode);
            Assert.Empty(await stderr);
            Assert.Equal("Ž||zadnji|true", (await stdout).ReplaceLineEndings("\n"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithTestGcc]
    public async Task CompiledTicTacToeCanShareScoresWithTheInterpreter()
    {
        using var scratch = new ScratchDirectory();
        string source = Path.Combine(AppContext.BaseDirectory, "Examples", "tic-tac-toe.arcticc");
        string target = Path.Combine(scratch.Path, "tic-tac-toe.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        string scores = Path.Combine(scratch.Path, "Rezultati Živa.txt");
        using var input = new StringReader("1\n4\n2\n5\n3\n");
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["run", source, "--", scores], input, output, error));
        Assert.Empty(error.ToString());
        Assert.Equal("1,0,0\n", File.ReadAllText(scores));

        var execution = await RunNative(target, scratch.Path, "1\n2\n3\n5\n4\n8\n", scores);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Contains("Doslej X=1 O=0 remi=0", execution.Output, StringComparison.Ordinal);
        Assert.Contains("Zmaga igralec O!", execution.Output, StringComparison.Ordinal);
        Assert.Equal("1,1,0\n", File.ReadAllText(scores));

        var next = await RunNative(target, scratch.Path, "q\n", scores);
        Assert.Equal(0, next.ExitCode);
        Assert.Empty(next.Error);
        Assert.Contains("Doslej X=1 O=1 remi=0", next.Output, StringComparison.Ordinal);
        Assert.Equal("1,1,0\n", File.ReadAllText(scores));

        var defaults = await RunNative(target, scratch.Path, "1\n4\n2\n5\n3\n");
        Assert.Equal(0, defaults.ExitCode);
        Assert.Empty(defaults.Error);
        Assert.Contains("Doslej X=0 O=0 remi=0", defaults.Output, StringComparison.Ordinal);
        Assert.Equal("1,0,0\n", File.ReadAllText(Path.Combine(scratch.Path, "tic-tac-toe-results.txt")));
    }

    [WithTestGcc]
    public async Task NativeLibrariesUseUtf8FilesAndPreserveArgumentValues()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("libraries.arcticc", """
            import "std:string" as str;
            import "std:fs" as fs;
            options = args();
            read = fs.readText(options[0]);
            invalid = fs.readText(options[1]);
            absent = fs.readText(options[2]);
            fields = str.split(str.trim(read.text), "::");
            saved = fs.writeText(options[0], fields[0] + "!\n");
            izpisi(read.ok + "|" + len(fields) + "|" + fields[1]);
            izpisi("|" + invalid.ok + "|" + invalid.missing + "|" + absent.missing);
            izpisi("|" + options[3] + "|" + len(options) + "|" + (options[4] == ""));
            izpisi("|" + str.parseNumber("-.5") + "|" + saved.ok);
            izpisi("|" + (str.parseNumber("9999999999999999999999999999999999") == null));
            """);
        string target = Path.Combine(scratch.Path, "libraries.exe");
        string text = Path.Combine(scratch.Path, "Besedilo Ž.txt");
        string invalid = Path.Combine(scratch.Path, "invalid.txt");
        string absent = Path.Combine(scratch.Path, "absent.txt");
        File.WriteAllText(text, " č::::\n", System.Text.Encoding.UTF8);
        File.WriteAllBytes(invalid, [0xff]);
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var execution = await RunNative(target, scratch.Path, null, text, invalid, absent, "--help", "");
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("true|3||false|false|true|--help|5|true|-0.5|true|true", execution.Output);
        Assert.Equal(new System.Text.UTF8Encoding(false).GetBytes("č!\n"), File.ReadAllBytes(text));
        Assert.Equal(4, Directory.GetFiles(scratch.Path).Length);
    }

    [WithTestGcc]
    public async Task HostedCoreLibrariesWorkInTheNativeExecutable()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("stdlib.arcticc", StandardLibraryTests.Source);
        string target = Path.Combine(scratch.Path, "stdlib.exe");
        string folder = Path.Combine(scratch.Path, "Poročila Ž");
        try
        {
            var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
                source, "-o", target);
            Assert.True(compiled.ExitCode == 0, compiled.Error);
            var execution = await RunNative(target, scratch.Path, "živjo\n", folder);
            Assert.True(execution.ExitCode == 0, execution.Error);
            Assert.Equal("končano\n", execution.Output);
            Assert.Equal("[INFO] živo\n", execution.Error.ReplaceLineEndings("\n"));
        }
        finally
        {
            StandardLibraryTests.CleanLibraryFolder(folder);
        }
    }

    [WithTestGcc]
    public async Task HostedTextFormatsRoundTripInTheNativeExecutable()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("formats.arcticc", StandardDataTests.RoundTripSource);
        string target = Path.Combine(scratch.Path, "formats.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);

        var execution = await RunNative(target, scratch.Path, null);
        Assert.True(execution.ExitCode == 0, execution.Error);
        Assert.Empty(execution.Error);
        Assert.Equal("ok", execution.Output);
    }

    [WithTestGcc]
    public async Task HostedRegexMatchesInterpreterAndReportsInvalidPatterns()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("regex.arcticc", StringRegexTests.Source);
        string target = Path.Combine(scratch.Path, "regex.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);

        var execution = await RunNative(target, scratch.Path);
        Assert.True(execution.ExitCode == 0, execution.Error);
        Assert.Empty(execution.Error);
        Assert.Equal("regex ok", execution.Output);

        var invalid = await RunNative(target, scratch.Path, null, "[z-a]");
        Assert.Equal(1, invalid.ExitCode);
        Assert.Empty(invalid.Output);
        Assert.Contains("regex", invalid.Error, StringComparison.OrdinalIgnoreCase);
    }

    [WithTestGcc]
    public async Task HostedPathMethodsAndGlobWorkInNativePrograms()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("paths.arcticc", """
            import "std:fs" as fs;
            import "std:path" as path;

            base = args()[0];
            file = path.join(base, "nested/Ž.arcticc");
            assert(path.fileName(file) == "Ž.arcticc");
            assert(path.directoryName(file) == path.join(base, "nested"));
            assert(path.relative(base, file) == path.normalize("nested/Ž.arcticc"));
            hits = fs.glob(base, "**/?.arcticc");
            assert(len(hits) == 1 and hits[0] == "nested/Ž.arcticc");
            print("paths ok");
            """);
        string target = Path.Combine(scratch.Path, "paths.exe");
        string nested = Directory.CreateDirectory(Path.Combine(scratch.Path, "nested")).FullName;
        string matched = Path.Combine(nested, "Ž.arcticc");
        string excluded = Path.Combine(nested, "ignored.arcticui");
        try
        {
            File.WriteAllText(matched, "");
            File.WriteAllText(excluded, "");

            var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!, source, "-o", target);
            Assert.True(compiled.ExitCode == 0, compiled.Error);
            var execution = await RunNative(target, scratch.Path, null, scratch.Path);
            Assert.True(execution.ExitCode == 0, execution.Error);
            Assert.Equal("paths ok", execution.Output);
        }
        finally
        {
            File.Delete(matched);
            File.Delete(excluded);
            Directory.Delete(nested);
        }
    }

    [WithTestGcc]
    public async Task HostedLineDiffMatchesInterpreter()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("diff.arcticc", LineDiffTests.LibrarySource);
        string target = Path.Combine(scratch.Path, "diff.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!, source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);

        var execution = await RunNative(target, scratch.Path);
        Assert.True(execution.ExitCode == 0, execution.Error);
        Assert.Empty(execution.Error);
        Assert.Equal("diff ok", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeCollectionsSurviveResizingAndCollectionDuringNestedCalls()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("cache.arcticc", """
            cache = dict();
            cache["shared" + 1] = ["module" + 2];
            func value() { return cache["shared1"][0]; }
            """);
        string payload = new('x', 512);
        string source = scratch.Write("collections.arcticc", $$"""
            import "cache.arcticc" as state;
            type Node { text; }
            values = list();
            push(values, 0);
            labels = dict();
            labels["first"] = null;

            func grow() {
                for (i = 0; i < 2048; i = i + 1) {
                    if (i < 128) {
                        push(values, i);
                        labels["key" + i] = Node("entry" + i);
                    }
                    temporary = "{{payload}}" + i;
                }
                return "ok";
            }

            func combine(left, right) { return left[0].text + "|" + right; }
            values[0] = combine([Node("held" + 7)], grow());
            labels["first"] = grow();
            izpisi(values[0] + "|" + len(values) + "|" + labels["first"]);
            izpisi("|" + labels["key127"].text + "|" + (labels["missing"] == null));
            izpisi("|" + remove(labels, "key0") + "|" + has(labels, "key0"));
            izpisi("|" + len(keys(labels)) + "|" + state.value());
            """);
        string target = Path.Combine(scratch.Path, "collections.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("held7|ok|257|ok|entry127|true|true|false|128|module2", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeHeapReclaimsUnreachableCyclesWhileTheProgramIsStillRunning()
    {
        using var scratch = new ScratchDirectory();
        string payload = new('x', 2048);
        string source = scratch.Write("heap.arcticc", $$"""
            type Node { text; children; }
            for (i = 0; i < 40000; i = i + 1) {
                items = list();
                table = dict();
                text = "{{payload}}" + i;
                item = Node(text, [items, table]);
                push(items, item);
                table[text] = items;
            }
            izpisi("done\n");
            preberi();
            """);
        string target = Path.Combine(scratch.Path, "heap.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = CreateNativeStartInfo(target, scratch.Path, redirectStandardInput: true);
        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            string? line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null)
            {
                await process.WaitForExitAsync(timeout.Token);
                Assert.Fail($"Native program exited with {process.ExitCode} before the memory check. {await stderr}");
            }
            Assert.Equal("done", line);

            // The strings alone exceed 78 MiB if retained until process exit.
            process.Refresh();
            Assert.InRange(process.PeakWorkingSet64, 1, 64L * 1024 * 1024);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
            Assert.Empty(await stderr);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    [WithTestGcc]
    public async Task NativeNamespacesShareStateAndFallthroughSkipsTheNextLabel()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("counter.arcticc", """
            count = 0;
            func next() { count = count + 1; return count; }
            type Counter { value; }
            """);
        string source = scratch.Write("features.arcticc", """
            count = 100;
            import "./counter.arcticc" as one;
            import "counter.arcticc" as two;
            import "counter.arcticc" as one;
            value = two.Counter(one.next() + two.next());
            values = [value];
            values[0].value = values[0].value * "+2.";
            switch (one.count) {
                case 2:
                    while (true) { fallthrough; }
                case missing():
                    izpisi((one == two) + "\0" + 'Ž' + ":" + values[0].value + ":" + count);
            }
            """);
        string target = Path.Combine(scratch.Path, "features.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var result = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var execution = await RunNative(target, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Empty(execution.Error);
        Assert.Equal("true\0Ž:6:100", execution.Output);
    }

    [WithTestGcc]
    public async Task NativeModulesExposeOnlyExportedCallablesWhenDeclared()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("counter.arcticc", """
            import "std:math" as nested;
            export = 10;
            type Counter { value; }
            func next(amount) { export = export + amount; return Counter(export); }
            export func add(amount) { return next(amount).value; }
            """);
        scratch.Write("point.arcticc", """
            export type Point { x; y; }
            type Hidden { value; }
            """);
        string source = scratch.Write("exports.arcticc", """
            import "counter.arcticc" as one;
            import "./counter.arcticc" as two;
            import "point.arcticc" as shape;
            arguments = args();
            if (len(arguments) > 0) {
                switch (arguments[0]) {
                    case "function": izpisi(one.next(izpisi("wrong")));
                    case "type": izpisi(one.Counter(izpisi("wrong")));
                    case "type-only": izpisi(shape.Hidden(izpisi("wrong")));
                    case "value": izpisi(one.export);
                    case "namespace": izpisi(one.nested);
                }
            }
            point = shape.Point(2, 3);
            izpisi(one.add(2) + "|" + two.add(3) + "|" + point.x + "," + point.y);
            """);
        string target = Path.Combine(scratch.Path, "exports.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var compilation = Compile("--gcc", gcc, source, "-o", target);

        Assert.Empty(compilation.Error);
        Assert.Equal(0, compilation.ExitCode);

        var success = await RunNative(target, scratch.Path);
        Assert.Equal(0, success.ExitCode);
        Assert.Equal("12|15|2,3", success.Output);
        Assert.Empty(success.Error);

        foreach (var (memberKind, diagnostic) in new[]
        {
            ("function", "Module callable 'next' is private."),
            ("type", "Module callable 'Counter' is private."),
            ("type-only", "Module callable 'Hidden' is private."),
            ("value", "Module value 'export' is private."),
            ("namespace", "Module value 'nested' is private."),
        })
        {
            var failure = await RunNative(target, scratch.Path, null, memberKind);
            Assert.Equal(1, failure.ExitCode);
            Assert.Empty(failure.Output);
            Assert.Contains(diagnostic, failure.Error, StringComparison.Ordinal);
        }
    }

    [WithTestGcc]
    public async Task NativeErrorsDoNotRunUnreachedExpressions()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("noisy.arcticc", """izpisi("wrong");""");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;

        var cases = new[]
        {
            ("index", """items = []; items[0] = izpisi("wrong");"""),
            ("missing", """import "std:math" as math; math.missing(izpisi("wrong"));"""),
            ("alias", """module = 0; import "noisy.arcticc" as module;"""),
            ("expects 0", """preberi(izpisi("wrong"));"""),
            ("expects 0", """readLine(izpisi("wrong"));"""),
        };

        for (int index = 0; index < cases.Length; index++)
        {
            var (diagnostic, program) = cases[index];
            string source = scratch.Write($"error-{index}.arcticc", program);
            string target = Path.Combine(scratch.Path, $"error-{index}.exe");
            var result = Compile("--gcc", gcc, source, "-o", target);
            Assert.Empty(result.Error);
            Assert.Equal(0, result.ExitCode);

            var execution = await RunNative(target, scratch.Path);
            Assert.Equal(1, execution.ExitCode);
            Assert.Empty(execution.Output);
            Assert.Contains(diagnostic, execution.Error, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunNative(
        string target, string workingDirectory, string? input = null, params string[] arguments)
    {
        var startInfo = CreateNativeStartInfo(
            target,
            workingDirectory,
            redirectStandardInput: input is not null);
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input);
                await process.StandardInput.FlushAsync(timeout.Token);
                process.StandardInput.Close();
            }

            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, (await stdout).ReplaceLineEndings("\n"), await stderr);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    private static ProcessStartInfo CreateNativeStartInfo(
        string target,
        string workingDirectory,
        bool redirectStandardInput)
    {
        var startInfo = new ProcessStartInfo(target)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = redirectStandardInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = redirectStandardInput
                ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
                : null,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        if (OperatingSystem.IsWindows())
            startInfo.Environment["PATH"] = Environment.SystemDirectory;
        return startInfo;
    }

    private static ProcessStartInfo CreateDisklessQemuStartInfo(
        string qemu,
        string image,
        bool serialConsole,
        int memoryMiB = 32)
    {
        var startInfo = new ProcessStartInfo(qemu)
        {
            WorkingDirectory = Path.GetDirectoryName(image)!,
            UseShellExecute = false,
            RedirectStandardInput = serialConsole,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = serialConsole ? new UTF8Encoding(false) : null,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        // The guest receives only the generated kernel. No block device or network is attached.
        foreach (string argument in new[]
        {
            "-machine", "pc,accel=tcg", "-m", memoryMiB.ToString(CultureInfo.InvariantCulture) + "M",
            "-no-user-config", "-nodefaults", "-display", "none", "-monitor", "none",
            "-serial", serialConsole ? "stdio" : "none", "-nic", "none", "-no-reboot",
        })
            startInfo.ArgumentList.Add(argument);
        if (!serialConsole)
        {
            startInfo.ArgumentList.Add("-debugcon");
            startInfo.ArgumentList.Add("stdio");
        }
        foreach (string argument in new[]
        {
            "-device", "isa-debug-exit,iobase=0xf4,iosize=0x04", "-kernel", image,
        })
            startInfo.ArgumentList.Add(argument);

        return startInfo;
    }

    private static async Task<string> ReadDisklessKernelSerialOutputAsync(string qemu, string image, int memoryMiB)
    {
        using var process = Process.Start(CreateDisklessQemuStartInfo(qemu, image, serialConsole: true, memoryMiB))!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
            return await stdout;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    private static async Task<string> SendConsoleCommandAsync(
        Process process,
        string command,
        CancellationToken cancellationToken)
    {
        await process.StandardInput.WriteAsync(command.AsMemory(), cancellationToken);
        await process.StandardInput.FlushAsync(cancellationToken);
        return await ReadUntilAsync(process.StandardOutput, "arcticc> ", cancellationToken);
    }

    private readonly record struct BootMemoryRange(bool Available, ulong Start, ulong End);

    private static IReadOnlyList<BootMemoryRange> ReadBootMemoryRanges(string output)
    {
        Assert.Contains("Memory map (end exclusive):", output, StringComparison.Ordinal);
        var ranges = new List<BootMemoryRange>();
        foreach (string line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            bool available = line.StartsWith("available ", StringComparison.Ordinal);
            if (!available && !line.StartsWith("reserved ", StringComparison.Ordinal))
                continue;

            string[] bounds = line[(line.IndexOf(' ') + 1)..].Split('-');
            Assert.Equal(2, bounds.Length);
            Assert.StartsWith("0x", bounds[0], StringComparison.Ordinal);
            Assert.StartsWith("0x", bounds[1], StringComparison.Ordinal);
            ulong start = ulong.Parse(bounds[0].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            ulong end = ulong.Parse(bounds[1].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            Assert.True(start < end, $"Expected a nonempty memory range: {line}");
            ranges.Add(new BootMemoryRange(available, start, end));
        }
        Assert.Contains(ranges, range => range.Available);
        Assert.Contains(ranges, range => !range.Available);
        return ranges;
    }

    private static void AssertUsableMemory(IReadOnlyList<BootMemoryRange> ranges, ulong start, ulong end)
    {
        Assert.Contains(ranges, range => range.Available && start >= range.Start && end <= range.End);
        Assert.DoesNotContain(ranges, range => !range.Available && start < range.End && end > range.Start);
    }

    private static ulong ReadAllocationAddress(string output)
    {
        string value = ReadSerialValue(output, "Dodeljeno: ");
        const string allocationSize = " (4096 B)";
        Assert.EndsWith(allocationSize, value, StringComparison.Ordinal);
        return ulong.Parse(value.AsSpan(0, value.Length - allocationSize.Length), CultureInfo.InvariantCulture);
    }

    private static ulong ReadSerialUnsigned(string output, string prefix) =>
        ulong.Parse(ReadSerialValue(output, prefix), CultureInfo.InvariantCulture);

    private static string ReadSerialValue(string output, string prefix)
    {
        string line = Assert.Single(output.ReplaceLineEndings("\n").Split('\n'),
            line => line.StartsWith(prefix, StringComparison.Ordinal));
        return line[prefix.Length..];
    }

    private static async Task<string> ReadUntilAsync(
        StreamReader reader,
        string marker,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var buffer = new char[1];
        int matched = 0;
        while (matched < marker.Length)
        {
            int count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (count == 0)
                Assert.Fail($"QEMU closed its serial output before '{marker}'. Output: {output}");

            char current = buffer[0];
            output.Append(current);
            matched = current == marker[matched]
                ? matched + 1
                : current == marker[0] ? 1 : 0;
        }

        return output.ToString();
    }

    private static (int ExitCode, string Output, string Error) Compile(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["compile", .. args], TextReader.Null, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    private sealed class ScratchDirectory : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-native-tests-");

        public string Path => _root.FullName;

        public string Write(string name, string content)
        {
            string path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            foreach (FileInfo file in _root.GetFiles())
                DeleteTestFile(file);
            _root.Delete();
        }

        private static void DeleteTestFile(FileInfo file)
        {
            const int sharingViolation = unchecked((int)0x80070020);
            const int lockViolation = unchecked((int)0x80070021);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    file.Delete();
                    return;
                }
                catch (IOException exception) when (OperatingSystem.IsWindows() && attempt < 8 &&
                    exception.HResult is sharingViolation or lockViolation)
                {
                    // Windows can briefly retain the executable after the test process exits.
                    Thread.Sleep(100);
                }
            }
        }
    }

    private sealed class WithTestGccAttribute : FactAttribute
    {
        public WithTestGccAttribute()
        {
            if (Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC") is not { Length: > 0 } path ||
                !File.Exists(path))
                Skip = "Set ARCTICC_TEST_GCC to a trusted native GCC executable to run this integration test.";
        }
    }

    private sealed class WithBootToolsAttribute : FactAttribute
    {
        public WithBootToolsAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ||
                !File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")))
                Skip = "Set ARCTICC_TEST_GCC and ARCTICC_TEST_QEMU to trusted tool paths to run the diskless boot test.";
        }
    }

    private sealed class WithDebugToolsAttribute : FactAttribute
    {
        public WithDebugToolsAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")) ||
                !File.Exists(Environment.GetEnvironmentVariable("ARCTICC_TEST_GDB")))
                Skip = "Set ARCTICC_TEST_GCC and ARCTICC_TEST_GDB to trusted tool paths to run the native debug test.";
        }
    }
}
