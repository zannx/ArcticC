using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class LanguageFeatureTests
{
    internal const string ProgramText = """
        import "std:json" as json;
        enum Action { Add = 1, Subtract, Skip }
        type Pair { first; second; }
        i = 99;
        item = 88;
        calls = 0;
        order = "";
        func mark(n) { order = order + n; return n; }
        func combine(x, y = -2, suffix = "!") {
            return $"{x}/{y}{suffix}";
        }
        func values() { calls = calls + 1; return [1, 2, 3, 4]; }
        func len(x) { return 100; }
        func total(action = Action.Add) {
            local i = 0;
            for (item : values()) {
                if (item == 2) { continue; }
                if (item == 4) { break; }
                switch (action) {
                    case Action.Add: i = i + item;
                    case Action.Subtract: i = i - item;
                    case Action.Skip: continue;
                }
            }
            return i;
        }
        assert(total() == 4 and calls == 1);
        assert(total(Action.Subtract) == -4 and calls == 2);
        assert(i == 99 and item == 88);
        assert(combine(y: mark(1), x: mark(2)) == "2/1!");
        assert(order == "12");
        assert(combine(9, suffix: "*") == "9/-2*");
        p = Pair(second: mark(3), first: mark(4));
        assert(order == "1234" and p.first == 4 and p.second == 3);
        func nullable(x = null, flag = true, ch = 'x') { return x == null and flag and ch == 'x'; }
        assert(nullable());
        { local i = i + 1; { local i = i + 1; assert(i == 101); } assert(i == 100); }
        for (local i = 0; i < 2; i = i + 1) { assert(i < 2); }
        assert(i == 99);
        numbers = list();
        push(numbers, 5);
        push(numbers, 6);
        local sum = 0;
        for (n : numbers) {
            for (n : [n, n]) { sum = sum + n; }
            sum = sum + n;
        }
        for (n : []) { assert(false); }
        assert(sum == 33);
        result = json.tryParse(text: "{\"answer\":42}");
        print($"{{{result.value["answer"]}}} {sum} {$"nested {order}"}");
        """;

    [Fact]
    public void LanguageFeaturesWorkTogetherInInterpreterAndStrictMode()
    {
        Assert.Null(SourceCheck.FindError(ProgramText, "feature.arcticc", strict: true));
        Assert.Equal("{42} 33 nested 1234", Run(ProgramText));
    }

    [Fact]
    public void SlovenianKeywordsAreOptInAndDoNotBreakBooleanAnd()
    {
        Assert.Equal("Rezultat 10", Run("""
            #jezik sl
            lokalno vsota = 0;
            naštevanje Faktor { Dvojni = 2 }
            za (tocka : [2, 3]) {
                če (res in tocka > 0) { vsota = vsota + tocka * Faktor.Dvojni; }
            }
            izpisi($"Rezultat {vsota}");
            """));
        Assert.Equal("6", Run("local = 1; enum = 2; lokalno = 3; print(local + enum + lokalno);"));
    }

    [Fact]
    public void HighlightsDeclarationsAndExpressionsWithoutReservingOrdinaryNames()
    {
        const string text = "local = 0; local i = $\"{2}\"; enum State { Ready }";
        var colors = Lexer.Highlight(text);
        Assert.Equal(new[] { "local", "enum" }, colors.Where(c => c.Kind == HighlightKind.Keyword)
            .Select(c => text.Substring(c.Start, c.Length)));
        Assert.DoesNotContain(colors, c => c.Kind == HighlightKind.Invalid);
        Assert.Contains(colors, c => c.Kind == HighlightKind.Number && text[c.Start] == '2');
    }

    [Theory]
    [InlineData("for (x : items) {}", "element iteration")]
    [InlineData("print($\"{1}\");", "string interpolation")]
    public void KernelDiagnosticsIdentifyHostedOnlyFeatures(string source, string reason)
    {
        var error = SourceCheck.FindError(source, null, freestanding: true, strict: true);
        Assert.Contains(reason, error?.Message);
    }

    [Fact]
    public void HttpGetSupportsOmittedAndNamedTimeoutWithoutSendingARequest()
    {
        const string source = """
            import "std:http" as http;
            http.get("example");
            http.get("example", timeoutMs: 2000);
            """;
        Assert.Null(SourceCheck.FindError(source, null, strict: true));
    }

    [Fact]
    public void LocalsCaptureTheirOwnBindingAndParametersShadowIt()
    {
        Assert.Equal("11,9,10", Run("""
            x = 10;
            func outer() {
                local x = x;
                func inc() { x = x + 1; return x; }
                func identity(x) { return x; }
                print(inc(), identity(9), x - 1);
            }
            outer();
            assert(x == 10);
            """));
    }

    [Fact]
    public void FormatDistinguishesCaseLabelsFromOtherColons()
    {
        const string text = """
            enum E{A,B}
            func f(a,b=2){return a+b;}
            for (n:[1,2]){switch(n){case E.A:print($"x = {f(b:3,a:n)}");case E.B:print("b");}}
            """;
        string formatted = SourceFormatter.Format(text, "format.arcticc");
        Assert.Contains("for (n : [1, 2])", formatted);
        Assert.Contains("f(b: 3, a: n)", formatted);
        Assert.Equal(formatted, SourceFormatter.Format(formatted, "format.arcticc"));
        Assert.Equal("b", Run(formatted));
    }

    [Theory]
    [InlineData("enum E { A, B } switch (1) { case E.A: break; }", "E.B")]
    [InlineData("enum E { A } print(E.B);", "Unknown member")]
    [InlineData("enum E { A, B = 0 }", "Duplicate enum value")]
    [InlineData("enum E { A } switch (0) { case E.A: case E.A: }", "Duplicate case")]
    [InlineData("enum E { A } enum F { B } switch (E.A) { case F.B: }", "Cannot mix")]
    [InlineData("local x = 1; local x = 2;", "Duplicate local")]
    [InlineData("for (;; local i = 0) {}", "increment")]
    [InlineData("for (x : [1]) {} print(x);", "Unknown variable")]
    [InlineData("func f(a = 0, b) {}", "required parameter")]
    [InlineData("func f(a = list()) {}", "must be literals")]
    [InlineData("func f(a, b) {} f(b: 1, 2);", "positional")]
    [InlineData("func f(a, b) {} f(1, a: 2);", "Duplicate argument")]
    [InlineData("func f(a, b = 0) {} f(b: 2);", "Missing argument")]
    [InlineData("func f(a) {} f(typo: 2);", "Unknown argument")]
    [InlineData("print($\"{1\");", "Unterminated")]
    [InlineData("print($\"}\");", "Escape")]
    public void InvalidProgramsAreReportedBeforeExecution(string source, string message)
    {
        var diagnostic = SourceCheck.FindError(source, "bad.arcticc", strict: true);
        Assert.NotNull(diagnostic);
        Assert.Contains(message, diagnostic.Message);
    }

    [Fact]
    public void InterpolationKeepsSourceLocationsAndSupportsDefaultArm()
    {
        var diagnostic = SourceCheck.FindError("print($\"x {missing}\");", "span.arcticc", strict: true);
        Assert.Equal(12, diagnostic?.Span.Column);
        Assert.Equal("ok", Run("enum E { A, B } switch (1) { case E.A: break; default: print(\"ok\"); }"));
    }

    private static string Run(string source)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader(source);
        int status = Program.Run(["run", "-"], input, output, error, false);
        Assert.True(status == 0, error.ToString());
        return output.ToString();
    }
}

public sealed partial class NativeCompilerTests
{
    [WithTestGcc]
    public async Task HostedLanguageFeaturesKeepUnaliasedLibraryLocalsPrivate()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("scores.arcticc", """
            local sum = 42;
            func total(values) {
                local sum = 0;
                for (score : values) { sum = sum + score; }
                return sum;
            }
            func initial() { return sum; }
            """);
        string source = scratch.Write("main.arcticc", """
            local sum = 99;
            score = 111;
            import "scores.arcticc";
            print(total([2, 4, 7]), sum, score, initial());
            """);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int status = Program.Run(["run", source], TextReader.Null, output, error);
        Assert.True(status == 0, error.ToString());
        Assert.Equal("13,99,111,42", output.ToString());

        string target = Path.Combine(scratch.Path, "scores.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);
        var result = await RunNative(target, scratch.Path);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal(output.ToString(), result.Output);
    }

    [WithTestGcc]
    public async Task HostedLanguageFeaturesKeepEvaluationOrderAndDefaultValues()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("features.arcticc", LanguageFeatureTests.ProgramText);
        string target = Path.Combine(scratch.Path, "features.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);
        var result = await RunNative(target, scratch.Path);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("{42} 33 nested 1234", result.Output);
    }
}
