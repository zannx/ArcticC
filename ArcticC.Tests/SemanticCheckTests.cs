using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class SemanticCheckTests
{
    [Theory]
    [InlineData("")]
    [InlineData("#jezik sl\n")]
    public void StrictModeChecksSlovenianOutput(string directive)
    {
        Assert.Null(SourceCheck.FindError(directive + "izpiši(1, 2); izpisi(3); print(4);", null, strict: true));
        var error = SourceCheck.FindError(directive + "izpiši();", null, strict: true);
        Assert.Contains("'izpiši' expects 1 argument", error?.Message);
    }

    [Theory]
    [InlineData("tocke = 10;\nprint(tocka);", "2:7", "Unknown variable 'tocka'")]
    [InlineData("func add(a, b) { return a + b; }\nprint(add(1));", "2:7", "'add' expects 2 argument(s), got 1")]
    [InlineData("type Meritev { temperatura; }\nm = Meritev(21);\nprint(m.temperatrua);", "3:9", "has no field 'temperatrua'")]
    [InlineData("type Point { x; }\np = Point(0);\np.y = 2;", "3:3", "has no field 'y'")]
    [InlineData("type Point { x; }\nPoint();", "2:1", "'Point' expects 1 argument")]
    [InlineData("pow(2);", "1:1", "'pow' expects 2 argument")]
    [InlineData("abs(x: 2);", "1:1", "does not accept named arguments")]
    [InlineData("print(value: 2);", "1:1", "does not accept named arguments")]
    [InlineData("if (true) { local item = 2; }\nprint(item);", "2:7", "Unknown variable 'item'")]
    [InlineData("mispell();", "1:1", "Unknown function 'mispell'")]
    [InlineData("func read(x, y = 0) { return x; }\nread(z: 5);", "2:1", "Unknown argument 'z'")]
    [InlineData("func outer() { hidden = 1; }\nprint(hidden);", "2:7", "Unknown variable 'hidden'")]
    public void StrictModeDiagnosesAtTheNameWithoutChangingTheDefault(string source, string position, string message)
    {
        var plain = Check(source, "check", "-");
        Assert.Equal(0, plain.Status);
        Assert.Empty(plain.Error);
        Assert.Equal("Syntax and imports OK.", plain.Output.TrimEnd());

        var strict = Check(source, "check", "--strict", "-");
        Assert.Equal(1, strict.Status);
        Assert.Empty(strict.Output);
        Assert.Contains($"<stdin>:{position}: error:", strict.Error);
        Assert.Contains(message, strict.Error);
    }

    [Fact]
    public void StrictModeSupportsForwardReferencesClosuresAndVariadicPrintingWithoutRunning()
    {
        var result = Check("""
            func outer(x, shift = 1) {
                func inner(y) { return x + y + offset; }
                return inner(shift);
            }
            offset = 2;
            if (true) { total = outer(x: 4); }
            for (i = 0; i < total; i = i + 1) { print(i, outer(2, 3)); }
            assert(false);
            """, "check", "-", "--strict");
        Assert.Empty(result.Error);
        Assert.Equal(0, result.Status);
        Assert.Equal("Syntax, imports and semantic checks OK.", result.Output.TrimEnd());
    }

    [Fact]
    public void EarlierCallsCanUseTheBuiltinOrOuterSignatureBeforeShadowing()
    {
        const string source = """
            print(sin(0));
            func sin() { return 7; }
            func outer() {
                print(sin());
                func sin(x) { return x; }
                print(sin(1));
            }
            outer();
            """;
        Assert.Null(SourceCheck.FindError(source, null, strict: true));
        Assert.Contains("expects 0 argument", SourceCheck.FindError(source + " sin(0);", null, strict: true)?.Message);
    }

    [Fact]
    public void LocalNamesAndElementLoopsUseTheirLexicalScope()
    {
        const string source = """
            type A { x; }
            type B { y; }
            local point = A(1);
            if (true) { local point = B(2); print(point.y); }
            for (item: [point.x]) { print(item); }
            """;
        Assert.Null(SourceCheck.FindError(source, null, strict: true));
    }

    [Fact]
    public void AWriteThroughAClosureInvalidatesInferredFieldsAndDynamicTargetsAreSkipped()
    {
        const string source = """
            type A { x; }
            type B { y; }
            point = A(1);
            func replace() { point = B(2); }
            func read(point) { return point.x; }
            replace();
            print(point.y, read(A(1)));
            """;
        Assert.Null(SourceCheck.FindError(source, null, strict: true));
    }

    [Theory]
    [InlineData("lib.size();", "'size' expects 1 argument")]
    [InlineData("lib.hidden();", "'hidden' is private")]
    [InlineData("lib.missing();", "no function or type 'missing'")]
    [InlineData("item = lib.Box(1); print(item.valeu);", "no field 'valeu'")]
    public void ResolvesModuleExportsFromTheEditorBuffer(string use, string message)
    {
        const string library = """
            export type Box { value; }
            export func size(box) { return box.value; }
            func hidden() { return 1; }
            """;
        string entry = Path.Combine(AppContext.BaseDirectory, "main.arcticc");
        SourceDiagnostic? error = SourceCheck.FindError("import \"lib.arcticc\" as lib;\n" + use, entry,
            readSourceModule: path => Parser.Parse(Lexer.Tokenize(library, path)), strict: true);
        Assert.NotNull(error);
        Assert.Contains(message, error.Message);
        Assert.Equal(entry, error.Span.FilePath);
        Assert.Equal(2, error.Span.Line);
    }

    [Fact]
    public void InlineImportsShareTheScopeButAliasedImportsRemainIsolated()
    {
        const string library = "func read() { return outer; }";
        const string source = "outer = 0; import \"lib.arcticc\"";
        static IReadOnlyList<Statement> Read(string path) => Parser.Parse(Lexer.Tokenize(library, path));
        Assert.Null(SourceCheck.FindError(source + "; print(read());", null, readSourceModule: Read, strict: true));
        SourceDiagnostic? error = SourceCheck.FindError(source + " as lib; print(lib.read());", null,
            readSourceModule: Read, strict: true);
        Assert.NotNull(error);
        Assert.Contains("Unknown variable 'outer'", error.Message);
        Assert.Equal("lib.arcticc", Path.GetFileName(error.Span.FilePath));
    }

    [Theory]
    [InlineData("import \"std:memory\"; memory.readByte(0);", "'readByte' expects 2 argument")]
    [InlineData("readChar(1);", "'readChar' expects 0 argument")]
    public void ChecksFreestandingIntrinsics(string source, string expected)
    {
        SourceDiagnostic? error = SourceCheck.FindError(source, null, freestanding: true, strict: true);
        Assert.NotNull(error);
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void ProcessImportsAreAvailableOnlyInTheProcessContext()
    {
        const string source = "import \"std:process\" as job; print(job.pid());";
        Assert.Null(SourceCheck.FindError(source, null, freestanding: true, strict: true, process: true));
        Assert.NotNull(SourceCheck.FindError(source, null, freestanding: true, strict: true, process: false));
    }

    [Fact]
    public void LongBinaryExpressionsDoNotRecurseThroughTheCallStack()
    {
        string source = "result = " + string.Concat(Enumerable.Repeat("1 + ", 15000)) + "missing;";
        Assert.Contains("Unknown variable 'missing'", SourceCheck.FindError(source, null, strict: true)?.Message);
    }

    private static (int Status, string Output, string Error) Check(string source, params string[] arguments)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int status = Program.Run(arguments, input, output, error);
        return (status, output.ToString(), error.ToString());
    }
}
