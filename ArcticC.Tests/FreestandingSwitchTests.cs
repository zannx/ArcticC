using System.Diagnostics;
using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    private const string SwitchModule = """
        switch (1) { case 1: baseline = 1; }
        func combine(a, b = 2) { return a * 10 + b; }
        func choose(first, second = 3) {
            switch (combine(first, b: second)) {
                case combine(a: baseline): result = 42; break;
                default: result = 17;
            }
            return result;
        }
        """;

    private const string SwitchApplication = """
        enum State { Idle, Ready }
        func show(value, fallback = "other") {
            switch (value) {
                case State.Idle: return "zero";
                case State.Ready: fallthrough;
                default: return fallback;
            }
        }
        local state = State.Ready;
        print(show(value: state));
        """;

    [Fact]
    public void FreestandingSwitchLinksModuleGlobalsLabelsLocalsAndNamedCalls()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("choice.arcticc", SwitchModule);
        const string source = """
            import "choice.arcticc" as m;
            switch (m.choose(second: 2, first: 1)) {
                case m.combine(4): print(m.baseline);
                default: print(m.choose(first: 1));
            }
            """;
        string path = scratch.Write("switch.arcticc", source);
        var program = FreestandingModules.Link(Parser.Parse(Lexer.Tokenize(source, path)), path);
        string assembly = FreestandingEmitter.Emit(program);
        Assert.Contains("call boot_equal", assembly, StringComparison.Ordinal);
        Assert.DoesNotContain("jmp boot_undefined_variable", assembly, StringComparison.Ordinal);
    }

    [Fact]
    public void FreestandingSwitchReportsOriginalArgumentNamesBeforeModuleQualification()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("choice.arcticc", SwitchModule);
        const string source = """
            import "choice.arcticc" as m;
            switch (1) { case m.choose(second: 2): break; }
            """;
        string path = scratch.Write("invalid.arcticc", source);
        var program = Parser.Parse(Lexer.Tokenize(source, path));
        var error = Assert.Throws<LanguageException>(() => FreestandingModules.Link(program, path));
        Assert.Contains("Missing argument 'first' for 'm.choose'", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, error.Span.Line);
        Assert.Equal(path, error.Span.FilePath);
    }

    [Fact]
    public void FreestandingSwitchEmitsProcessCodeForEnumLabelsAndDefaultValues()
    {
        var program = Parser.Parse(Lexer.Tokenize(SwitchApplication));
        string assembly = FreestandingEmitter.EmitUserProgram(program);
        Assert.Contains("call boot_equal", assembly, StringComparison.Ordinal);
        Assert.DoesNotContain("jmp boot_undefined_variable", assembly, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("switch (1.5) { default: }", "whole 32-bit")]
    [InlineData("switch (1) { case 1: break; case [2]: }", "array literals")]
    [InlineData("switch (1) { case 1: break; default: missing(); }", "missing")]
    [InlineData("func f(a, b = 2) {} f(b: 3);", "Missing argument 'a'")]
    [InlineData("func f(a, b = 2) {} f(1, a: 2);", "Duplicate argument 'a'")]
    [InlineData("func f(a = 1) {} f(z: 2);", "Unknown argument 'z'")]
    [InlineData("func f(a = 1.5) {} f();", "whole 32-bit")]
    [InlineData("print(value: 1);", "named arguments")]
    public void FreestandingSwitchAndCallValidationMatchesForKernelAndProcess(string source, string message)
    {
        var program = Parser.Parse(Lexer.Tokenize(source));
        var kernel = Assert.Throws<LanguageException>(() => FreestandingEmitter.Emit(program));
        var process = Assert.Throws<LanguageException>(() => FreestandingEmitter.EmitUserProgram(program));
        Assert.Contains(message, kernel.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(kernel.Message, process.Message);
    }

    [Fact]
    public void FreestandingSwitchRejectsNamedArgumentsForTargetLibraries()
    {
        var kernel = Parser.Parse(Lexer.Tokenize("""import "std:memory"; memory.allocate(bytes: 1);"""));
        var process = Parser.Parse(Lexer.Tokenize("""import "std:process"; process.exit(code: 0);"""));
        Assert.Contains("named arguments", Assert.Throws<LanguageException>(() =>
            FreestandingEmitter.Emit(kernel)).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("named arguments", Assert.Throws<LanguageException>(() =>
            FreestandingEmitter.EmitUserProgram(process)).Message, StringComparison.OrdinalIgnoreCase);
    }

    [WithTestGcc]
    public void FreestandingSwitchBuildsAnApplicationWithNamedAndDefaultArguments()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("switch.arcticc", SwitchApplication);
        string package = NativeCompiler.CompileProcessPackage(source, gccPath: Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"));
        Assert.True(ProcessPackage.Read(package).IndexOf("other"u8) >= 0);
    }

    [WithBootTools]
    public async Task FreestandingSwitchEvaluatesInSourceOrderAndBalancesStackInQemu()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("choice.arcticc", SwitchModule);
        string source = scratch.Write("switch.arcticc", """
            import "choice.arcticc" as m;
            calls = 0;
            func mark(number) { calls = calls * 10 + number; return number; }
            switch (mark(2)) {
                default: print("bad");
                case "2": print("bad");
                case mark(1): print("bad");
                case mark(2):
                    print("A");
                    switch (null) {
                        case null: while (true) { fallthrough; }
                        default: print("B"); break;
                    }
                    if (true) { fallthrough; }
                case mark(3): print("C"); break;
                case 2: print("bad");
            }
            print(calls);
            switch (true) {
                case 1: print("bad");
                default: print("D"); fallthrough;
                case 8: print("E"); fallthrough;
            }
            switch (9) { case 1: print("bad"); }
            switch ("hello") { case "hello": print("F"); default: print("bad"); }
            calls = 0;
            print(m.choose(second: mark(2), first: mark(1)));
            print(calls);
            print(m.choose(first: 1));
            func recurse(n) {
                switch (n) {
                    case 0: return 0;
                    case recurse(n - 1) + 1: return n;
                    default: return -1;
                }
            }
            print("|"); print(recurse(5));
            sum = 0;
            count = 0;
            for (i = 0; i < 30000; i = i + 1) {
                switch (i % 3) {
                    case 0: continue;
                    case 1:
                        while (true) { break; }
                        sum = sum + 1;
                        break;
                    default: sum = sum + 10;
                }
                count = count + 1;
            }
            print("|"); print(sum); print("|"); print(count);
            """);
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string qemu = Environment.GetEnvironmentVariable("ARCTICC_TEST_QEMU")!;
        string image = NativeCompiler.Compile(source, null, gcc, CompilationTarget.Freestanding);
        using var process = Process.Start(CreateDisklessQemuStartInfo(qemu, image, serialConsole: false))!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            Assert.Empty(await error);
            Assert.Equal("ABC212DEF422117|5|110000|20000", await output);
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
}
