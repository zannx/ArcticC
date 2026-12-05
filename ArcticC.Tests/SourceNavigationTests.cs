using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class SourceNavigationTests
{
    [Fact]
    public void FindsTheLocalFunctionIdentifierBeforeAnIncompleteStatement()
    {
        using var scratch = new SourceDirectory();
        string path = scratch.PathFor("main.arcticc");
        const string source = """
            func vsota(a, b) { return a + b; }
            result = vs|ota(2, 3);
            unfinished =
            """;

        AssertTarget(Find(source, path), path, line: 1, column: 6, length: "vsota".Length);
    }

    [Fact]
    public void FindsTheNearestLexicalFunctionRatherThanTheTopLevelFunction()
    {
        using var scratch = new SourceDirectory();
        string path = scratch.PathFor("main.arcticc");
        const string source = """
            func value() { return 1; }
            func outer() {
                func value() { return 2; }
                return val|ue();
            }
            """;

        AssertTarget(Find(source, path), path, line: 3, column: 10, length: "value".Length);
    }

    [Fact]
    public void ResolvesSlovenianUnicodeAliasAndExportedName()
    {
        using var scratch = new SourceDirectory();
        string target = scratch.Write("račun.arcticc", """
            #jezik sl
            export func seštej(a, b) { vrni a + b; }
            """);
        const string source = """
            #jezik sl
            uvozi "./račun.arcticc" kot račun;
            izpisi(račun.seš|tej(2, 3));
            """;

        AssertTarget(Find(source, scratch.PathFor("main.arcticc")), target, line: 2, column: 13, length: "seštej".Length);
    }

    [Theory]
    [InlineData("Do|daj(1, 2)", "Dodaj", 3, 13)]
    [InlineData("Ce|na(3)", "Cena", 2, 13)]
    public void ResolvesOnlyTheDeclaredExportedCallable(string markedCall, string name, int line, int column)
    {
        using var scratch = new SourceDirectory();
        string target = WriteModule(scratch);
        string source = $"import \"./racun.arcticc\" as racun;\nvalue = racun.{markedCall};";

        AssertTarget(Find(source, scratch.PathFor("main.arcticc")), target, line, column, name.Length);
    }

    [Theory]
    [InlineData("po|moc()")]
    [InlineData("Sk|rita(3)")]
    [InlineData("do|daj(1, 2)")]
    public void PrivateOrDifferentlyCasedModuleMembersDoNotResolve(string markedCall)
    {
        using var scratch = new SourceDirectory();
        _ = WriteModule(scratch);
        string source = $"import \"./racun.arcticc\" as racun;\nvalue = racun.{markedCall};";

        Assert.Null(Find(source, scratch.PathFor("main.arcticc")));
    }

    [Fact]
    public void FindsTheDefinitionInAnOpenDependencyBuffer()
    {
        using var scratch = new SourceDirectory();
        scratch.Write("arcticc.json", """{"dependencies":{"racun":"./racun.arcticc"}}""");
        string target = scratch.Write("racun.arcticc", "export func Dodaj(a, b) { return a + b; }");
        var openSources = new Dictionary<string, string>
        {
            [target] = """
                ° Unsaved module edit °

                export func Dodaj(a, b) { return a + b + 1; }
                """,
        };
        const string source = """
            import "dep:racun" as racun;
            value = racun.Do|daj(1, 2);
            """;

        AssertTarget(Find(source, scratch.PathFor("main.arcticc"), openSources), target, line: 3, column: 13, length: "Dodaj".Length);
        Assert.StartsWith("export func", File.ReadAllText(target), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("import \"./nested/ra|cun.arcticc\" as racun;")]
    [InlineData("import \"./nested/racun.arcticc\" as ra|cun;")]
    public void NavigatingAnImportOpensItsExactPhysicalFileEvenIfTheModuleIsIncomplete(string source)
    {
        using var scratch = new SourceDirectory();
        scratch.Write("racun.arcticc", "func decoy() { return 1; }");
        string target = scratch.Write("nested/racun.arcticc", "func unfinished(");

        AssertTarget(Find(source, scratch.PathFor("main.arcticc")), target, line: 1, column: 1, length: 0);
    }

    [Fact]
    public void AnIncompleteModuleDoesNotExposeAFunctionAsAnImplicitExport()
    {
        using var scratch = new SourceDirectory();
        scratch.Write("racun.arcticc", "func hidden() {}\nunfinished =\nexport func publicName() {}");
        const string source = "import \"./racun.arcticc\" as racun;\nracun.hi|dden();";

        Assert.Null(Find(source, scratch.PathFor("main.arcticc")));
    }

    [Theory]
    [InlineData("func pozdrav() {}\n° poz|drav() °")]
    [InlineData("func pozdrav() {}\nprint(\"poz|drav()\");")]
    [InlineData("func pozdrav() {}\nprint(\"./ma|in.arcticc\");")]
    [InlineData("import \"std:ma|th\" as math;")]
    [InlineData("func pozdrav() {}\nvalue = poz|drav;")]
    public void DoesNotGuessAtNonCallSymbolsOrNonPhysicalImports(string source)
    {
        using var scratch = new SourceDirectory();
        string path = scratch.Write("main.arcticc", "func pozdrav() {}");

        Assert.Null(Find(source, path));
    }

    [Theory]
    [InlineData("func Dodaj(a, b) {}\nfunc Dodaj(a, b) {}\nDo|daj(1, 2);")]
    [InlineData("° import \"./racun.arcticc\" as calc; °\ncalc.Do|daj(1, 2);")]
    [InlineData("import \"./racun.arcticc\" as calc;\nimport \"./other.arcticc\" as calc;\ncalc.Do|daj(1, 2);")]
    [InlineData("import \"./racun.arcticc\" as calc;\nfunc test(calc) { return calc.Do|daj(1, 2); }")]
    [InlineData("import \"./racun.arcticc\" as calc;\ncalc = 0;\ncalc.Do|daj(1, 2);")]
    public void DoesNotChooseBetweenAmbiguousOrShadowedCandidates(string source)
    {
        using var scratch = new SourceDirectory();
        _ = WriteModule(scratch);
        scratch.Write("other.arcticc", "export func Dodaj(a, b) { return a - b; }");

        Assert.Null(Find(source, scratch.PathFor("main.arcticc")));
    }

    [Fact]
    public void DesignerHandlerCanResolveAnInlineImportedFunction()
    {
        using var scratch = new SourceDirectory();
        string entryPath = scratch.PathFor("main.arcticc");
        string target = scratch.Write("events.arcticc", "° comment °\nfunc OnClick(value) { return value; }");

        SourceDefinition? result = SourceNavigation.FindHandlerDefinition("import \"./events.arcticc\";",
            entryPath, "OnClick", new Dictionary<string, string>(), freestanding: false, processWindow: false,
            cancellationToken: CancellationToken.None);

        AssertTarget(result, target, line: 2, column: 6, length: "OnClick".Length);
    }

    [Fact]
    public void ProcessWindowHandlersResolveOnlyValidFunctionsInTheirOwnSource()
    {
        using var scratch = new SourceDirectory();
        string entryPath = scratch.PathFor("window.arcticc");
        scratch.Write("external.arcticc", "func ImportedClick() { return 0; }");
        const string source = """
            import "./external.arcticc";
            func LocalClick() { return 0; }
            func WithParameter(value) { return value; }
            """;

        SourceDefinition? FindHandler(string name) => SourceNavigation.FindHandlerDefinition(source, entryPath, name,
            new Dictionary<string, string>(), freestanding: true, processWindow: true, cancellationToken: CancellationToken.None);

        AssertTarget(FindHandler("LocalClick"), entryPath, line: 2, column: 6, length: "LocalClick".Length);
        Assert.Null(FindHandler("ImportedClick"));
        Assert.Null(FindHandler("WithParameter"));
    }

    private static SourceDefinition? Find(string sourceWithCaret, string path,
        IReadOnlyDictionary<string, string>? openSources = null)
    {
        int caret = sourceWithCaret.IndexOf('|');
        Assert.True(caret >= 0);
        return SourceNavigation.FindDefinition(sourceWithCaret.Remove(caret, 1), path, caret,
            openSources ?? new Dictionary<string, string>(), freestanding: false, cancellationToken: CancellationToken.None);
    }

    private static void AssertTarget(SourceDefinition? result, string path, int line, int column, int length)
    {
        SourceDefinition actual = Assert.IsType<SourceDefinition>(result);
        Assert.Equal(new SourceSpan(line, column) { FilePath = path }, actual.Span);
        Assert.Equal(length, actual.Length);
    }

    private static string WriteModule(SourceDirectory scratch) => scratch.Write("racun.arcticc", """
        type Skrita { value; }
        export type Cena { znesek; }
        export func Dodaj(a, b) { return a + b; }
        func pomoc() { return 0; }
        """);

    private sealed class SourceDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-navigation-tests-");

        internal string PathFor(string relativePath) => Path.GetFullPath(relativePath, root.FullName);

        internal string Write(string relativePath, string content)
        {
            string path = PathFor(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => root.Delete(recursive: true);
    }
}
