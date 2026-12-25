using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    [Theory]
    [InlineData("while (i < n) { x = step(x, i); i = i + 1; }", false)]
    [InlineData("for (i = 0; i < len(data); i = i + 1) { x = step(x, data[i]); }", true)]
    [InlineData("for (value : data) { x = step(x, value); }", true)]
    public void IntegerLoopsGenerateGuardedCodeOnlyOutsideDebugBuilds(string loop, bool readsSequence)
    {
        var program = Parser.Parse(Lexer.Tokenize($$"""
            func step(a, b) { return (a + b) % 1000003; }
            func work(data, n) { i = 0; x = 0; {{loop}} return x; }
            """));
        string release = CEmitter.Emit(program, "loop.arcticc");
        Assert.Contains("call_depth < AC_MAX_CALL_DEPTH", release);
        Assert.Contains("ac_matches_call(scope,", release);
        Assert.Contains("ac_integer_loop_retry_", release);
        Assert.Equal(readsSequence, release.Contains("ac_integer_sequence(", StringComparison.Ordinal));
        Assert.Contains("ac_prepare_call(scope,", release);

        string debug = CEmitter.Emit(program, "loop.arcticc", debug: true);
        Assert.DoesNotContain("ac_integer_loop_retry_", debug);
        Assert.DoesNotContain("ac_matches_call(scope,", debug);
        Assert.DoesNotContain("ac_integer_sequence(", debug);
    }

    [Theory]
    [InlineData("func f(a) { return a + captured; }", "x = f(x);")]
    [InlineData("func f(a) { x = 42; return a; }", "x = f(x);")]
    [InlineData("func f(a) { return f(a); }", "x = f(x);")]
    [InlineData("func f(a = 0) { return a; }", "x = f();")]
    [InlineData("func f(a) { return a; }", "x = f(a: x);")]
    [InlineData("func f(a) { return a; }", "x = f(x, 2);")]
    [InlineData("func f(a) { return a; }", "x = f(pop(data));")]
    [InlineData("", "data[i] = x;")]
    [InlineData("", "data = data[i];")]
    [InlineData("", "x = data[i]; push(data, x);")]
    [InlineData("", "if (i == 1) { continue; }")]
    public void IntegerLoopsKeepDynamicDispatchForUnsupportedBodies(string declaration, string body)
    {
        var program = Parser.Parse(Lexer.Tokenize($$"""
            captured = 1;
            {{declaration}}
            data = [1, 2, 3];
            x = 0;
            for (i = 0; i < len(data); i = i + 1) { {{body}} }
            """));
        Assert.DoesNotContain("ac_integer_loop_retry_", CEmitter.Emit(program, "dynamic.arcticc"));
    }

    [WithTestGcc]
    public async Task NativeIntegerLoopsPreserveOrderBindingsAndPartialIterations()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("optimized.arcticc", """
            func add(a, b) { return a + b; }
            func twice(x) { return x * 2; }
            func step(s, i) { return (s + i) % 1000003; }
            func checksum(n) {
                i = 0;
                s = 0;
                while (i < n) { s = step(s, i); i = i + 1; }
                return s;
            }
            assert(checksum(1000000) == 6);

            func sum(seq) {
                local total = 0;
                for (value : seq) { total = add(total, twice(value)); }
                return total;
            }
            value = "outside";
            assert(sum([1, 2, 3]) == 12);
            assert(sum([]) == 0);
            data = list();
            for (i = 1; i <= 12000; i = i + 1) { push(data, i); }
            assert(sum(data) == 144012000);
            push(data, 0.25);
            assert(sum(data) == 144012000.5);
            assert(value == "outside");

            last = "unmodified";
            func fold(seq, total) {
                for (local j = 0; j < len(seq); j = j + 1) {
                    last = j;
                    total = add(total, seq[j]);
                }
                return total;
            }
            assert(fold([], 3) == 3 and last == "unmodified");
            assert(fold([1, 1, 1], 2147483646) == 2147483649 and last == 2);
            assert(fold([1, 2, "x", 4], 0) == "3x4" and last == 3);
            assert(fold([1, 2], "s") == "s12");

            func shadow(data) {
                func add(a, b) { return a - b; }
                func len(seq) { return 1; }
                local total = 10;
                for (local j = 0; j < len(data); j = j + 1) { total = total + data[j]; }
                for (value : data) { total = add(total, value); }
                return total;
            }
            assert(shadow([2, 3]) == 7);
            local untouched = "not entered";
            for (local j = 0; j < 0; j = j + 1) { untouched = later(j); }
            assert(untouched == "not entered");
            func later(x) { return x + 1; }
            func constructor() {
                type twice { field; }
                local j = 0;
                result = 0;
                while (j < 2) { result = twice(j); j = j + 1; }
                return result.field;
            }
            assert(constructor() == 1);
            print("ok");
            """);
        string target = Path.Combine(scratch.Path, "optimized.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var compile = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(compile.Error);
        Assert.Equal(0, compile.ExitCode);
        var run = await RunNative(target, scratch.Path);
        Assert.Empty(run.Error);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("ok", run.Output);
    }

    [WithTestGcc]
    public async Task NativeIntegerLoopsReportErrorsAtTheOriginalOperation()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("guard.arcticc", """
            func remainder(x, y) { return x % y; }
            func first(x, y) { return x; }
            func advance(x) { return x + 1; }
            func depth(n) {
                if (n > 0) { return depth(n - 1); }
                local i = 0;
                while (i < 1) { i = advance(i); }
                return i;
            }
            func read(values, start) {
                total = 0;
                while (start < 3) {
                    start = start + 1;
                    total = total + values[start];
                }
                return total;
            }
            mode = args()[0];
            if (mode == "depth") { depth(255); }
            if (mode == "array") { read([1, 2, 3], 0); }
            if (mode == "list") { read(list(), -2); }
            i = 0;
            while (i < 5) { i = first(i + 1, remainder(1, 3 - i)); }
            """);
        string target = Path.Combine(scratch.Path, "guard.exe");
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        var compile = Compile("--gcc", gcc, source, "-o", target);
        Assert.Empty(compile.Error);
        Assert.Equal(0, compile.ExitCode);
        foreach (var (argument, line, expected) in new[]
        {
            ("remainder", 1, "Cannot take the remainder with a zero divisor."),
            ("array", 14, "Array index 3 is out of range for length 3."),
            ("list", 14, "List index is out of bounds for length 0."),
            ("depth", 7, "Maximum function call depth exceeded.")
        })
        {
            var run = await RunNative(target, scratch.Path, null, argument);
            Assert.Equal(1, run.ExitCode);
            Assert.Empty(run.Output);
            Assert.Contains($"guard.arcticc:{line}:", run.Error);
            Assert.Contains(expected, run.Error);
        }
    }
}
