using ArcticC.Syntax;
using ArcticC.Tooling;
using System.Text.Json;
using System.Xml.Linq;

namespace ArcticC.Tests;

public sealed class ModularProjectTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-modules-");
    private string PathFor(string relative) => Path.GetFullPath(relative, root.FullName);
    private string Write(string relative, string source)
    {
        string path = PathFor(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
        return path;
    }

    private static (int Status, string Output, string Error) Invoke(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int status = Program.Run(args, TextReader.Null, output, error, false);
        return (status, output.ToString().ReplaceLineEndings("\n"), error.ToString());
    }

    [Fact]
    public void ModularTemplateRunsTestsAndCanBePublishedAsAPreview()
    {
        string project = PathFor("Trip");
        Assert.Equal(0, Invoke("new", "modular", project, "--github").Status);
        Assert.True(File.Exists(Path.Combine(project, ".github", "workflows", "arcticc.yml")));
        Assert.Equal((0, "Lakeside · 25 km\n", ""), Invoke("run", project));
        Assert.Equal(0, Invoke("check", "--strict", project).Status);
        Assert.Equal(0, Invoke("test", project).Status);
        var preview = Invoke("github", "trip", "--starter", "modular", "--dry-run");
        Assert.Equal(0, preview.Status);
        Assert.Contains("src/report.arcticc", preview.Output);
        Assert.Contains("src/distance.arcticc", preview.Output);
        Assert.Contains("tests/trip.test.arcticc", preview.Output);
    }

    [Fact]
    public void DottedNamespacesAreRelativeAndShareStateWithQuotedImports()
    {
        Write("src/main.arcticc", """
            import data.counter;
            import "./data/counter.arcticc" as same;
            print(counter.next() + same.next());
            """);
        Write("src/data/counter.arcticc", """
            import step;
            count = 0;
            export func next() { count = step.advance(count); return count; }
            """);
        Write("src/data/step.arcticc", "export func advance(x) { return x + 1; }");
        Assert.Equal((0, "3", ""), Invoke("run", root.FullName));
        Assert.Equal(0, Invoke("check", "--strict", root.FullName).Status);
        Assert.Equal(3, ModuleGraph.Read(root.FullName).Nodes.Count);
        Write("main.arcticc", "print(42);");
        Assert.Equal((0, "42", ""), Invoke("run", root.FullName));
    }

    [Fact]
    public void SlovenianAliasesTypesCompletionAndNavigationUseSameNamespace()
    {
        var path = Write("src/podatki/cene.arcticc", """
            func hidden() { return 0; }
            export type Cena { znesek; }
            export func cena(x) { return Cena(x); }
            """);
        string source = "#jezik sl\nuvozi src.podatki.cene as p;\nizpiši(p.cena(5).znesek);";
        string main = Write("main.arcticc", source);
        Assert.Equal((0, "5", ""), Invoke("run", main));
        string prefix = source[..source.IndexOf("cena(5)", StringComparison.Ordinal)];
        var query = ModuleCompletion.Query(prefix, prefix.Length, main, true);
        Assert.Equal(new[] { "Cena", "cena" }, query.Members.Select(m => m.Name).Order(StringComparer.Ordinal));
        var target = SourceNavigation.FindDefinition(source, main, prefix.Length + 1,
            new Dictionary<string, string>(), false, default);
        Assert.Equal(path, target?.Span.FilePath);
        Assert.Equal(3, target!.Span.Line);
        foreach (string part in new[] { "src", "podatki", "cene" })
        {
            var file = SourceNavigation.FindDefinition(source, main, source.IndexOf(part, StringComparison.Ordinal) + 1,
                new Dictionary<string, string>(), false, default);
            Assert.Equal(path, file?.Span.FilePath);
        }
    }

    [Theory]
    [InlineData("import a..b;")]
    [InlineData("import .missing;")]
    [InlineData("import example.;")]
    [InlineData("import example as ;")]
    [InlineData("import src/b;")]
    public void RejectsMalformedNamespaces(string source) =>
        Assert.Throws<LanguageException>(() => Parser.Parse(Lexer.Tokenize(source)));

    [Fact]
    public void GraphReadsUnsavedSourcesAndNeverExecutesInitializers()
    {
        string path = Write("main.arcticc", "import missing;");
        string shared = Write("shared.arcticc", "assert(false);");
        Write("child.arcticc", "import shared;");
        var graph = ModuleGraph.Read(path, new Dictionary<string, string>
        {
            [path] = "import shared; import child;",
            [shared] = "import \"std:math\" as math; assert(false);"
        });
        Assert.Empty(graph.Issues);
        Assert.Equal(4, graph.Nodes.Count);
        Assert.Equal(4, graph.Edges.Count);
        var layout = graph.Layout();
        Assert.All(graph.Edges, edge => Assert.True(layout[edge.To].Column > layout[edge.From].Column));
    }

    [Fact]
    public void GraphExportsDependencyAliasesAndPreservesInvalidEdges()
    {
        Write("arcticc.json", """{"dependencies":{"trip":"./data/lib.arcticc"}}""");
        Write("data/lib.arcticc", """import "../main.arcticc" as cycle;""");
        string entry = Write("main.arcticc", "import \"dep:trip\" as trip;\nimport missing;");
        var result = Invoke("graph", entry, "--json");
        Assert.Equal(1, result.Status);
        Assert.Contains("Circular import", result.Error);
        using var doc = JsonDocument.Parse(result.Output);
        JsonElement graph = doc.RootElement;
        Assert.Equal(3, graph.GetProperty("nodes").GetArrayLength());
        Assert.Equal("data/lib.arcticc", graph.GetProperty("nodes")[1].GetProperty("name").GetString());
        Assert.True(graph.GetProperty("edges")[1].GetProperty("cycle").GetBoolean());
        Assert.Equal(2, graph.GetProperty("issues").GetArrayLength());
        Assert.Contains("color=red", Invoke("graph", entry, "--dot").Output);
        Assert.Equal(2, Invoke("graph", entry, "--json", "--dot").Status);
    }

    [Fact]
    public void SvgEscapesNamesAndTextOutputRetainsLineNumbers()
    {
        Write("a&b.arcticc", "export func test() { return 7; }");
        Write("main.arcticc", "\nimport \"./a&b.arcticc\" as data;");
        var result = Invoke("graph", root.FullName, "--svg");
        Assert.Equal(0, result.Status);
        var svg = XElement.Parse(result.Output);
        Assert.Equal("svg", svg.Name.LocalName);
        Assert.Contains("a&b.arcticc", svg.Value);
        Assert.Contains("main.arcticc:2 -> a&b.arcticc as data", Invoke("graph", root.FullName).Output);
    }

    [Fact]
    public void InvalidProjectAndBuildFlagsProduceDiagnostics()
    {
        Assert.Contains("main.arcticc", Invoke("run", root.FullName).Error);
        Assert.Equal(2, Invoke("graph", root.FullName).Status);
        Assert.Equal(2, Invoke("compile", ".", "--incremental", "--incremental").Status);
        Assert.Equal(2, Invoke("compile", ".", "--target", "freestanding", "--incremental").Status);
    }

    public void Dispose() => root.Delete(true);
}
