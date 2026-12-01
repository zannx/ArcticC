using System.Buffers.Binary;
using System.Diagnostics;

namespace ArcticC.Tests;

public sealed class NativeCompilerTests
{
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

    [Theory]
    [InlineData("""izpisi(21);""", 8)]
    [InlineData("""func main() { izpisi("Zivjo"); }""", 1)]
    [InlineData("""import "other.arcticc";""", 1)]
    public void FreestandingRejectsStatementsOutsideTheBootProfile(string program, int column)
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("unsupported.arcticc", program);
        string target = System.IO.Path.Combine(scratch.Path, "unsupported.bin");

        var result = Compile(source, "--target", "freestanding", "-o", target);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(source, result.Error, StringComparison.Ordinal);
        Assert.StartsWith($":1:{column}:", result.Error[source.Length..], StringComparison.Ordinal);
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
        string source = scratch.Write("hello world.arcticc", """izpisi("Zivjo iz ArcticC\n");""");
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

    [WithBootTools]
    public async Task FreestandingBootsInQemuWithNoDisks()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("greeting.arcticc", """izpisi("Zivjo iz ArcticC\n");""");
        string image = System.IO.Path.ChangeExtension(source, ".bin");
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var result = Compile("--target", "freestanding", "--gcc", gcc, source);
        Assert.Empty(result.Error);
        Assert.Equal(0, result.ExitCode);

        var startInfo = new ProcessStartInfo(qemu)
        {
            WorkingDirectory = scratch.Path,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        // The guest is passed only the generated kernel. No block devices or network are attached.
        foreach (string argument in new[]
        {
            "-machine", "pc,accel=tcg", "-m", "32M",
            "-no-user-config", "-nodefaults", "-display", "none", "-monitor", "none",
            "-serial", "none", "-nic", "none", "-no-reboot", "-debugcon", "stdio",
            "-device", "isa-debug-exit,iobase=0xf4,iosize=0x04", "-kernel", image,
        })
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            Assert.Empty(await stderr);
            Assert.Equal(33, process.ExitCode);
            Assert.Equal("Zivjo iz ArcticC\n", (await stdout).ReplaceLineEndings("\n"));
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
                for (i = 0; i < 5; i = i + 1) {
                    switch (i) {
                        case 1: continue;
                        case 4: break;
                        default:
                    }
                    add(i);
                }
                return total;
            }

            if (false and missing()) { izpisi("wrong"); }
            if (true or missing()) { izpisi("native:\n"); }
            izpisi(compute(2));
            izpisi("\0");
            izpisi(" quote: \"");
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
    public async Task NativePreberiFlushesThePromptAndReadsUtf8LinesUntilEof()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("input.arcticc", """
            izpisi("Vnos: ");
            first = preberi();
            blank = preberi();
            last = preberi();
            eof = preberi();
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

    private static (int ExitCode, string Output, string Error) Compile(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["compile", ..args], TextReader.Null, output, error);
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
                file.Delete();
            _root.Delete();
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
}
