using ArcticC.Compiler;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class TypeAnnotationTests
{
    [Theory]
    [InlineData("local count: number = \"2\";", "Variable 'count' expects 'number', got 'string'")]
    [InlineData("local count: number = 1; count = false;", "Variable 'count' expects 'number', got 'bool'")]
    [InlineData("local x = true; local y: number = x;", "Variable 'y' expects 'number', got 'bool'")]
    [InlineData("local label: string = 1 + 2;", "expects 'string', got 'number'")]
    [InlineData("local result: number = 1 + \"x\";", "expects 'number', got 'string'")]
    [InlineData("local x: bool = null;", "expects 'bool', got 'null'")]
    [InlineData("local x: unknown = 1;", "Unknown type 'unknown'")]
    [InlineData("local x: void = 1;", "only valid as a function return type")]
    [InlineData("local x: = 1;", "Expected a type name")]
    [InlineData("local x: number = true * 2;", "Operator '*' expects 'number', got 'bool'")]
    [InlineData("local x: number = 1; if (x) { print(x); }", "Condition expects 'bool'")]
    [InlineData("local items: list = list(); items[false] = 2;", "Index of 'list' expects 'number'")]
    [InlineData("local items: dict = dict(); print(items[1]);", "Index of 'dict' expects 'string'")]
    [InlineData("func f(a: bool = 1) {}", "Default for 'a' in 'f' expects 'bool'")]
    [InlineData("func f(a: bool, b = 1) {} f(b: 2, a: 1);", "Argument 'a' of 'f' expects 'bool'")]
    [InlineData("func f(a: number) { a = false; }", "Variable 'a' expects 'number'")]
    [InlineData("func f(a: number) { func g() { a = true; } }", "Variable 'a' expects 'number'")]
    [InlineData("local a: bool = true; func g() { a = 0; }", "Variable 'a' expects 'bool'")]
    [InlineData("func f(): number { return true; }", "Return from 'f' expects 'number', got 'bool'")]
    [InlineData("func f(): bool { return; }", "must return 'bool'")]
    [InlineData("func f(): void { return 7; }", "cannot return a value")]
    [InlineData("func f(): number { if (false) { return 1; } }", "may finish without returning")]
    [InlineData("func f(): number { switch (0) { case 0: break; default: return 1; } }", "may finish without returning")]
    [InlineData("func f(): number { return 2; } local y: char = f();", "expects 'char', got 'number'")]
    [InlineData("type P { x: number; y; } P(y: 2, x: true);", "Argument 'x' of 'P' expects 'number'")]
    [InlineData("type P { x: number; } p = P(0); p.x = false;", "Field 'x' expects 'number'")]
    [InlineData("type P { x: number; } func f(p: P): bool { return p.x; }", "expects 'bool', got 'number'")]
    [InlineData("type P { x; } func f(p: P) { print(p.y); }", "Type 'P' has no field 'y'")]
    [InlineData("type P { x; } type Q { x; } local p: P = Q(1);", "expects 'P', got 'Q'")]
    [InlineData("func f(): bool { return g(); } func g(): number { return 1; }", "expects 'bool', got 'number'")]
    public void ReportsContradictionsEvenWithoutStrictAndBeforeSideEffects(string program, string message)
    {
        foreach (string[] args in new string[][] { ["check", "-"], ["check", "--strict", "-"], ["run", "-"] })
        {
            var result = Execute("print(\"ran\");\n" + program, args);
            Assert.Equal(1, result.Code);
            Assert.Empty(result.Output);
            Assert.Contains("<stdin>:2:", result.Error);
            Assert.Contains(message, result.Error);
        }
    }

    [Fact]
    public void MixedSignaturesDefaultsShadowingAndRecursionWorkTogether()
    {
        const string program = """
            type Reading { value: number; unit: string; tag; }
            func factorial(n: number): number {
                if (n <= 1) { return 1; }
                return n * factorial(n - 1);
            }
            func describe(item: Reading, prefix, suffix: string = "!"): string {
                local text: string = $"{prefix}{item.value}{item.unit}{suffix}";
                return text;
            }
            local item: Reading = Reading(unit: "m", value: factorial(3), tag: null);
            { local item: bool = false; assert(not item); }
            print(describe(prefix: "d=", item: item));
            """;
        Assert.Null(SourceCheck.FindError(program, null, strict: true));
        var result = Execute(program, "run", "-");
        Assert.Empty(result.Error);
        Assert.Equal("d=6m!", result.Output);
    }

    [Fact]
    public void DynamicValuesRemainDynamicAndOrdinaryNamesAreNotReserved()
    {
        const string program = """
            func identity(value) { return value; }
            func display(value: any): void { print(value); return; }
            local string = "s";
            local number = 1;
            local bool = false;
            local result: number = identity(number);
            local mixed: any = null;
            mixed = string;
            mixed = bool;
            local data: array = [mixed, "two", result];
            local items: list = list();
            push(items, data[2]);
            local totals: dict = dict();
            totals["sum"] = items[0];
            display(totals["sum"]);
            """;
        var result = Execute(program, "run", "-");
        Assert.Empty(result.Error);
        Assert.Equal("1", result.Output);
        Assert.Null(SourceCheck.FindError("func f(x): number { return x; }", null));
        Assert.Null(SourceCheck.FindError("local a: any = 1; local b: string = a;", null));
    }

    [Fact]
    public void SlovenianAnnotationsAreContextualAndRetainTheirSpelling()
    {
        const string program = """
            #jezik sl
            tip Meritev { vrednost: število; }
            func opis(m: Meritev, veljavno: logično = res): niz {
                če (veljavno) { vrni $"T={m.vrednost}"; }
                sicer { vrni "ni podatka"; }
            }
            lokalno rezultat: niz = opis(Meritev(23));
            izpisi(rezultat);
            """;
        Assert.Equal("T=23", Execute(program, "run", "-").Output);
        Assert.Contains("func opis(m: Meritev, veljavno: logično = true): niz", Execute(program, "api", "-").Output);
        Assert.Contains("Unknown type 'število'", SourceCheck.FindError("local x: število = 1;", null)?.Message);
    }

    [Fact]
    public void ControlFlowIncludesSwitchFallthroughAndNestedReturns()
    {
        const string program = """
            func get(i: number): number {
                func inner(): bool { return false; }
                switch (i) {
                    case 1: fallthrough;
                    case 2: return 2;
                    default: while (true) { return 3; }
                }
            }
            print(get(1), get(2), get(4));
            """;
        Assert.Equal("2,2,3", Execute(program, "run", "-").Output);
    }

    [Fact]
    public void CrossModuleTypesUseTheDeclaringScopeAndRespectExports()
    {
        const string library = """
            export type Point { x: number; }
            type Hidden { y; }
            export func get(p: Point, offset: number = 1): number { return p.x + offset; }
            """;
        const string prefix = """
            import "shapes.arcticc" as shapes;
            import "./shapes.arcticc" as same;
            import "other.arcticc" as other;
            local p: same.Point = shapes.Point(2);
            """;
        string entry = Path.Combine(AppContext.BaseDirectory, "main.arcticc");
        SourceDiagnostic? Check(string body) => SourceCheck.FindError(prefix + "\n" + body, entry,
            readSourceModule: path => Parser.Parse(Lexer.Tokenize(library, path)));
        Assert.Null(Check("local x: number = same.get(p);"));
        Assert.Null(Check("import \"./shapes.arcticc\" as shapes; local q: shapes.Point = p;"));
        Assert.Contains("different declaration of 'Point'", Check("other.get(p);")?.Message);
        Assert.Contains("Type 'shapes.Hidden' is private", Check("local h: shapes.Hidden = null;")?.Message);
        Assert.Contains("expects 'bool', got 'number'", Check("local x: bool = same.get(p);")?.Message);
        var diagnostic = Check("shapes.get(offset: true, p: p);");
        Assert.NotNull(diagnostic);
        Assert.Contains("Argument 'offset' of 'get' expects 'number'", diagnostic.Message);
        Assert.Equal(entry, diagnostic.Span.FilePath);
        Assert.Equal(5, diagnostic.Span.Line);
        Assert.Equal(20, diagnostic.Span.Column);
    }

    [Fact]
    public void ModuleBodyErrorsUseTheImportedSourceLocation()
    {
        var diagnostic = SourceCheck.FindError("import \"bad.arcticc\" as lib;", null, readSourceModule: path =>
            Parser.Parse(Lexer.Tokenize("export func f(): number {\n return true;\n}", path)));
        Assert.NotNull(diagnostic);
        Assert.Equal("bad.arcticc", Path.GetFileName(diagnostic.Span.FilePath));
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.Equal(9, diagnostic.Span.Column);
    }

    [Fact]
    public void FormattingKeepsTypeColonsDistinctFromCaseLabelsNamedArgumentsAndLoops()
    {
        const string program = """
            type Box{x:number;}
            func get(x:Box,r:number=2):number{
            switch(x.x){case 1:local n:number=0;return n;default:return r;}}
            for(local i:number=0;i<2;i=i+1){for (x:[Box(1)]){get(x:x);}}
            """;
        string formatted = SourceFormatter.Format(program, "demo.arcticc");
        Assert.Contains("func get(x: Box, r: number = 2): number {", formatted);
        Assert.Contains("case 1:\n            local n: number = 0;", formatted.ReplaceLineEndings("\n"));
        Assert.Contains("for (local i: number = 0;", formatted);
        Assert.Contains("for (x : [Box(1)])", formatted);
        Assert.Contains("get(x: x);", formatted);
        Assert.Equal(formatted, SourceFormatter.Format(formatted, "demo.arcticc"));
        Assert.Null(SourceCheck.FindError(formatted, null, strict: true));
    }

    [Fact]
    public void ApiAndCompletionShowTypesWithoutChangingInsertionNames()
    {
        const string source = "export type Box { value: number; } export func read(b: Box, n: number = 1): number { return b.value + n; }";
        const string signature = "read(b: Box, n: number = 1): number";
        string api = Execute(source, "api", "-").Output;
        Assert.Contains("export type Box { value: number; }", api);
        Assert.Contains("export func " + signature, api);
        string incomplete = source + " local x: number = rea";
        var completion = Assert.Single(LocalCompletion.Query(incomplete, incomplete.Length, null, false).Items);
        Assert.Equal(signature, completion.DisplayText);
        Assert.Equal(new[] { "b", "n" }, completion.Parameters);
    }

    [Fact]
    public void NavigatesTypeReferencesInLocalAndImportedAnnotations()
    {
        string entry = Path.Combine(AppContext.BaseDirectory, "main.arcticc");
        string path = Path.Combine(AppContext.BaseDirectory, "lib.arcticc");
        var sources = new Dictionary<string, string> { [path] = "export type Box { x: number; }" };
        const string source = """
            import "lib.arcticc" as lib;
            type Wrap { box: lib.Box; }
            func id(b: lib.Box): lib.Box { return b; }
            local box: lib.Box = lib.Box(1);
            local wrapper: Wrap = Wrap(box);
            """;
        int selected = source.IndexOf("Box", StringComparison.Ordinal);
        var definition = SourceNavigation.FindDefinition(source, entry, selected, sources, false, default);
        Assert.Equal(path, definition?.Span.FilePath);
        var imported = SourceNavigation.FindReferences(source, entry, selected, sources, [path], false, default);
        Assert.Equal(6, imported?.References.Count);
        selected = source.IndexOf(": Wrap", StringComparison.Ordinal) + 2;
        var local = SourceNavigation.FindReferences(source, entry, selected, sources, [path], false, default);
        Assert.Equal(3, local?.References.Count);
    }

    [Fact]
    public void LongExpressionsAreCheckedIteratively()
    {
        string source = "local text: string = " + string.Concat(Enumerable.Repeat("1 + ", 15000)) + "1;";
        Assert.Contains("expects 'string', got 'number'", SourceCheck.FindError(source, null)?.Message);
    }

    [Fact]
    public void FreestandingAndProcessChecksAlsoEnforceTypes()
    {
        const string source = "func next(i: number): number { return i + 1; } print(next(false));";
        Assert.Contains("expects 'number', got 'bool'", SourceCheck.FindError(source, null, freestanding: true)?.Message);
        Assert.Contains("expects 'number', got 'bool'", SourceCheck.FindError(source, null, freestanding: true,
            strict: true, process: true)?.Message);
    }

    private static (int Code, string Output, string Error) Execute(string source, params string[] args)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = Program.Run(args, input, output, error);
        return (code, output.ToString(), error.ToString());
    }
}

public sealed partial class NativeCompilerTests
{
    [Theory]
    [InlineData("native")]
    [InlineData("freestanding")]
    public void TypedCompileErrorPrecedesCompilerInvocation(string target)
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("typed.arcticc", "func f(): number { return false; }");
        string binary = Path.Combine(scratch.Path, target == "freestanding" ? "out.bin" : "out.exe");
        var result = Compile(source, "--target", target, "--gcc", Path.Combine(scratch.Path, "missing-gcc"), "-o", binary);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Return from 'f' expects 'number', got 'bool'", result.Error);
        Assert.False(File.Exists(binary));
    }

    [WithTestGcc]
    public void TypedFreestandingModuleLinksBeforeCodeGeneration()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("arithmetic.arcticc", "export func add(x: number, y: number = 1): number { return x + y; }");
        string source = scratch.Write("typed.arcticc", """
            import "arithmetic.arcticc" as math;
            local x: number = math.add(x: 2);
            print(x);
            """);
        string binary = Path.Combine(scratch.Path, "typed.bin");
        var result = Compile(source, "--target", "freestanding", "--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            "-o", binary);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.NotEmpty(File.ReadAllBytes(binary));
    }

    [WithTestGcc]
    public async Task TypedModuleCompilesWithNamedArgumentsAndDefaults()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("data.arcticc", """
            export type Box { value: number; }
            export func add(b: Box, scale: number = 2): number { return b.value * scale; }
            """);
        string source = scratch.Write("typed.arcticc", """
            import "data.arcticc" as data;
            local b: data.Box = data.Box(value: 3);
            print(data.add(b: b), data.add(scale: 4, b: b));
            """);
        string binary = Path.Combine(scratch.Path, OperatingSystem.IsWindows() ? "typed.exe" : "typed");
        var result = Compile(source, "--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!, "-o", binary);
        Assert.True(result.ExitCode == 0, result.Error);
        var execution = await RunNative(binary, scratch.Path);
        Assert.Equal(0, execution.ExitCode);
        Assert.Equal("6,12", execution.Output);
    }
}
