using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class SourceReferenceTests
{
    [Fact]
    public void FollowsCallableScopeAndIgnoresTextAndSameNamedDeclarations()
    {
        using var scratch = new SourceFixture();
        const string marked = """
            func Go() { return 1; }
            func Other() {
                func Go() { return 2; }
                return Go();
            }
            ° Go() °
            print("Go()");
            x = Go;
            Go|();
            """;
        string path = scratch.PathFor("main.arcticc");

        SourceReferenceSearchResult result = RequireFound(marked, path);

        Assert.Collection(result.References,
            declaration => AssertReference(declaration, path, 1, 6, "Go", true),
            usage => AssertReference(usage, path, 9, 1, "Go", false));
        Assert.Equal(0, result.SkippedFiles);
    }

    [Fact]
    public void FindsUnicodeExportedFunctionInDifferentAliasAndUnsavedModule()
    {
        using var scratch = new SourceFixture();
        string module = scratch.Write("račun.arcticc", """
            export func seštej(a, b) { return a + b; }
            """);
        string main = scratch.PathFor("main.arcticc");
        string other = scratch.Write("other.arcticc", """
            import "./račun.arcticc" as suma;
            suma.seštej(3, 5);
            func Local(suma) { suma = 2; return suma.seštej(1, 1); }
            """);
        string unrelated = scratch.Write("unrelated.arcticc", """
            func seštej(a, b) { return a - b; }
            seštej(1, 2);
            """);
        string invalid = scratch.Write("invalid.arcticc", """
            import "./račun.arcticc" as suma;
            suma = 1;
            suma.seštej(5, 6);
            """);
        const string draftModule = """
            #jezik sl
            ° neshranjen naslov °
            export func seštej(a, b) { vrni a + b; }
            """;
        const string marked = """
            #jezik sl
            uvozi "./račun.arcticc" kot račun;
            račun.seš|tej(2, 4);
            """;

        SourceReferenceSearchResult result = RequireFound(marked, main, [other, unrelated, invalid, module],
            new Dictionary<string, string> { [module] = draftModule });

        Assert.Equal(draftModule, result.Definition.TargetText);
        Assert.Collection(result.References,
            declaration => AssertReference(declaration, module, 3, 13, "seštej", true),
            usage => AssertReference(usage, main, 3, 7, "seštej", false),
            usage => AssertReference(usage, other, 2, 6, "seštej", false));
        Assert.Equal(0, result.SkippedFiles);
    }

    [Fact]
    public void IncludesHostedConstructorsButRejectsFreestandingTypes()
    {
        using var scratch = new SourceFixture();
        string module = scratch.PathFor("module.arcticc");
        string caller = scratch.Write("caller.arcticc", """
            import "./module.arcticc" as shapes;
            point = shapes.Point(2);
            """);
        const string marked = """
            export type Po|int { x; }
            """;
        var overlays = new Dictionary<string, string> { [module] = "export type Point { x; }" };

        SourceReferenceSearchResult result = RequireFound(marked, module, [caller], overlays);
        Assert.Collection(result.References,
            declaration => AssertReference(declaration, module, 1, 13, "Point", true),
            usage => AssertReference(usage, caller, 2, 16, "Point", false));
        Assert.Null(Find(marked, module, [caller], overlays, freestanding: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindsReferencesInAnInlineImportUsingItsActualCallerScope(bool freestanding)
    {
        using var scratch = new SourceFixture();
        string helper = scratch.Write("helper.arcticc", "func Helper() { return Step(); }");
        string entry = scratch.Write("entry.arcticc", """
            import "./helper.arcticc";
            func Step() { return 1; }
            Step();
            """);

        SourceReferenceSearchResult result = RequireFound("func Helper() { return St|ep(); }",
            helper, [helper, entry], freestanding: freestanding);

        Assert.Collection(result.References,
            declaration => AssertReference(declaration, entry, 2, 6, "Step", true),
            usage => AssertReference(usage, entry, 3, 1, "Step", false),
            usage => AssertReference(usage, helper, 1, 24, "Step", false));
    }

    [Fact]
    public void OmitsAnInlineUsageWithDifferentCallersResolvingToDifferentDefinitions()
    {
        using var scratch = new SourceFixture();
        string helper = scratch.Write("helper.arcticc", "func Helper() { return Step(); }");
        const string firstSource = """
            import "./helper.arcticc";
            func St|ep() { return 1; }
            Step();
            """;
        string first = scratch.Write("first.arcticc", firstSource.Replace("|", "", StringComparison.Ordinal));
        string second = scratch.Write("second.arcticc", """
            import "./helper.arcticc";
            func Step() { return 2; }
            Step();
            """);

        SourceReferenceSearchResult result = RequireFound(firstSource, first, [first, second, helper]);

        Assert.Collection(result.References,
            declaration => AssertReference(declaration, first, 2, 6, "Step", true),
            usage => AssertReference(usage, first, 3, 1, "Step", false));
        Assert.Null(Find("func Helper() { return Ste|p(); }", helper, [first, second]));
    }

    [Fact]
    public void ReportsIncompleteFilesAndKeepsKnownLocalReferences()
    {
        using var scratch = new SourceFixture();
        string main = scratch.PathFor("app.arcticc");
        string missing = scratch.PathFor("missing.arcticc");
        const string marked = """
            func Up|date() { return 1; }
            Update();
            unfinished =
            """;

        SourceReferenceSearchResult result = RequireFound(marked, main, [missing]);

        Assert.Equal(2, result.SkippedFiles);
        Assert.Collection(result.References,
            declaration => AssertReference(declaration, main, 1, 6, "Update", true),
            usage => AssertReference(usage, main, 2, 1, "Update", false));
    }

    [Theory]
    [InlineData("func Th|ing() {}\nfunc Thing() {}\nThing();")]
    [InlineData("func Thing() {}\nfunc Thing() {}\nThi|ng();")]
    [InlineData("func Thing() {}\nprint(\"Th|ing()\");")]
    [InlineData("func Thing() {}\nvalue = Th|ing;")]
    [InlineData("print(\"hello\");\npri|nt(\"again\");")]
    public void DeclinesAnAmbiguousOrNonCallableSelection(string marked)
    {
        using var scratch = new SourceFixture();
        Assert.Null(Find(marked, scratch.PathFor("main.arcticc"), []));
    }

    [Fact]
    public void CancelsBeforeReadingWorkspaceFiles()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => SourceNavigation.FindReferences("func main() {}", null, 6,
            new Dictionary<string, string>(), [], freestanding: false, cancellation.Token));
    }

    private static SourceReferenceSearchResult RequireFound(string marked, string path, IReadOnlyList<string>? files = null,
        IReadOnlyDictionary<string, string>? overlays = null, bool freestanding = false) =>
        Assert.IsType<SourceReferenceSearchResult>(Find(marked, path, files ?? [], overlays, freestanding));

    private static SourceReferenceSearchResult? Find(string marked, string path, IReadOnlyList<string> files,
        IReadOnlyDictionary<string, string>? overlays = null, bool freestanding = false)
    {
        int position = marked.IndexOf('|');
        Assert.True(position >= 0);
        return SourceNavigation.FindReferences(marked.Remove(position, 1), path, position,
            overlays ?? new Dictionary<string, string>(), files, freestanding, CancellationToken.None);
    }

    private static void AssertReference(SourceReference result, string path, int line, int column, string name, bool declaration)
    {
        Assert.Equal(new SourceSpan(line, column) { FilePath = path }, result.Span);
        Assert.Equal(declaration, result.IsDeclaration);
        Assert.Equal(name.Length, result.Length);
        Assert.Equal(name, result.SourceText.ReplaceLineEndings("\n").Split('\n')[line - 1].Substring(column - 1, result.Length));
    }

    private sealed class SourceFixture : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-reference-tests-");

        internal string PathFor(string name) => Path.Combine(root.FullName, name);

        internal string Write(string name, string content)
        {
            string path = PathFor(name);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => root.Delete(recursive: true);
    }
}
