using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    // One fixture exercises the English and Slovenian keyword modes on both targets.
    private static string WriteIzpisiProgram(ScratchDirectory scratch)
    {
        scratch.Write("english.arcticc", """
            export func show() {
                izpiši("English", 2, true);
                izpisi("|");
                print("legacy");
            }
            """);
        return scratch.Write("main.arcticc", """
            #jezik sl
            uvozi "english.arcticc" kot en;
            func korak(vrednost) {
                izpiši(vrednost);
                vrni vrednost;
            }
            en.show();
            print("|");
            lokalno rezultat = izpiši("sl", korak(1), korak(2), neres, nič);
            izpisi("|", rezultat, res);
            """);
    }

    private const string IzpisiOutput = "English,2,true|legacy|12sl,1,2,false,|,,true";

    [WithTestGcc]
    public async Task IzpisiNativePrintsInBothKeywordModesAndPreservesArgumentOrder()
    {
        using var scratch = new ScratchDirectory();
        string entry = WriteIzpisiProgram(scratch);
        string binary = NativeCompiler.Compile(entry, null, Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"),
            CompilationTarget.Native);
        var result = await RunNative(binary, scratch.Path);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal(IzpisiOutput, result.Output);
    }

    [WithTestGcc]
    public async Task IzpisiNativeRejectsReservedCallablesAndInvalidCallsWithOriginalSpelling()
    {
        using var scratch = new ScratchDirectory();
        string entry = scratch.Write("reserved.arcticc", """
            mode = args()[0];
            if (mode == "function") { func izpiši(x) { return x; } }
            if (mode == "type") { type izpiši { x; } }
            if (mode == "legacy") { func izpisi(x) { return x; } }
            if (mode == "empty") { izpiši(); }
            if (mode == "named") { izpiši(value: 2); }
            func print(x) { return x * 2; }
            izpiši("Živjo", print(3));
            """);
        string binary = NativeCompiler.Compile(entry, null, Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"),
            CompilationTarget.Native);
        var valid = await RunNative(binary, scratch.Path, null, "normal");
        Assert.True(valid.ExitCode == 0, valid.Error);
        Assert.Equal("Živjo,6", valid.Output);
        foreach (var (mode, expected) in new[]
        {
            ("function", "Function 'izpiši' is already defined"),
            ("type", "Type 'izpiši' is already defined"),
            ("legacy", "Function 'izpisi' is already defined"),
            ("empty", "'izpiši' expects 1 argument(s), got 0"),
            ("named", "'izpiši' does not accept named arguments"),
        })
        {
            var failure = await RunNative(binary, scratch.Path, null, mode);
            Assert.Equal(1, failure.ExitCode);
            Assert.Empty(failure.Output);
            Assert.Contains(expected, failure.Error, StringComparison.Ordinal);
        }
    }

    [WithBootTools]
    public async Task IzpisiFreestandingPrintsIdenticalOutputInDisklessQemu()
    {
        using var scratch = new ScratchDirectory();
        string entry = WriteIzpisiProgram(scratch);
        string image = NativeCompiler.Compile(entry, null, Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"),
            CompilationTarget.Freestanding);
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        Assert.Equal(IzpisiOutput, await ReadDisklessKernelSerialOutputAsync(qemu, image, memoryMiB: 32));
    }

    [Theory]
    [InlineData("izpiši")]
    [InlineData("izpisi")]
    public void IzpisiFreestandingAndProcessAliasesAreReserved(string name)
    {
        var program = Parser.Parse(Lexer.Tokenize($"func {name}(x) {{ return x; }}"));
        string expected = $"the function name '{name}' is reserved.";
        Assert.Contains(expected, Assert.Throws<LanguageException>(() => FreestandingEmitter.Emit(program)).Message);
        Assert.Contains(expected, Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(program)).Message);

        var importing = Parser.Parse(Lexer.Tokenize("import \"lib.arcticc\" as lib;"));
        var error = Assert.Throws<LanguageException>(() => FreestandingModules.Link(importing, null, _ => program));
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("izpiši();", "function 'izpiši' expects 1 argument(s), got 0.")]
    [InlineData("izpiši(value: 2);", "function 'izpiši' does not accept named arguments.")]
    public void IzpisiFreestandingAndProcessDiagnosticsKeepTheAccent(string source, string expected)
    {
        var program = Parser.Parse(Lexer.Tokenize(source));
        Assert.Contains(expected, Assert.Throws<LanguageException>(() => FreestandingEmitter.Emit(program)).Message);
        Assert.Contains(expected, Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(program)).Message);
    }

    [WithTestGcc]
    public void IzpisiProcessBuildsWithAllThreeSpellings()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("printing.arcticc", """
            #jezik sl
            izpiši("new", 1, res);
            izpisi("old");
            print("english");
            """);
        string package = Path.Combine(scratch.Path, "printing.acapp");
        using var error = new StringWriter();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        int status = Program.Run(["app", "build", source, "-o", package, "--gcc", gcc],
            TextReader.Null, TextWriter.Null, error);
        Assert.True(status == 0, error.ToString());
        ReadOnlySpan<byte> data = ProcessPackage.Read(package);
        Assert.True(data.IndexOf("new"u8) >= 0);
        Assert.True(data.IndexOf("old"u8) >= 0);
        Assert.True(data.IndexOf("english"u8) >= 0);
    }
}
