using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class ModuleRefactorTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-refactor-");
    private readonly Dictionary<string, string> sources = [];

    public void Dispose() => root.Delete(recursive: true);

    private string Add(string name, string text)
    {
        string path = Path.GetFullPath(name + ".arcticc", root.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        sources.Add(path, text);
        return path;
    }

    private SourceNavigation.RefactorProject Project() => new(sources);

    private void Apply(ModulePlan plan)
    {
        foreach (ModuleChange edit in plan.Changes)
        {
            Assert.Equal(sources[edit.Path], edit.Before);
            Assert.Equal(edit.Before, File.ReadAllText(edit.Path)); // Preview did not write files.
            File.WriteAllText(edit.Path, edit.After);
            sources[edit.Path] = edit.After;
        }
    }

    private static string Run(string path)
    {
        using var output = new StringWriter();
        new Interpreter(output).Execute(Parser.Parse(Lexer.Tokenize(File.ReadAllText(path), path)), path);
        return output.ToString();
    }

    [Fact]
    public void ImportUsesEligibleExportsAndLeavesStringsCommentsAndDirectiveUntouched()
    {
        string main = Add("app/main", "#jezik sl\r\n° dvakrat(3) °\r\nizpiši(dvakrat(4), dvakrat(2), \"dvakrat(3)\");");
        string target = Add("src/račun", "export func dvakrat(n) { return n * 2; }");
        Add("src/private", "func dvakrat(n) { return n; } export func shown() { return 1; }");
        Add("src/bad", "export func dvakrat() { return 1; }");
        Add("src/effect", "print(42); export func dvakrat(x) { return x; }");
        ModulePlan plan = Assert.Single(Project().AutoImports(main, sources[main].IndexOf("dvakrat(4)", StringComparison.Ordinal)));
        Assert.Equal(target, plan.Target);
        Apply(plan);
        Assert.Equal("#jezik sl\r\n° dvakrat(3) °\r\nimport \"../src/račun.arcticc\" as račun;\r\n" +
            "izpiši(račun.dvakrat(4), račun.dvakrat(2), \"dvakrat(3)\");", sources[main]);
        Assert.Equal("8,4,dvakrat(3)", Run(main));
    }

    [Fact]
    public void ImportHandlesMultipleCandidatesAndAvoidsShadowing()
    {
        string main = Add("main", "func label(radius) { return Point(radius).x; } print(label(9));");
        Add("radius", "export type Point { x; }");
        Add("other", "export type Point { x; }");
        var options = Project().AutoImports(main, sources[main].IndexOf("Point", StringComparison.Ordinal));
        Assert.Equal(2, options.Count);
        Apply(options.Single(p => p.Name == "radius2.Point"));
        Assert.Equal("9", Run(main));
    }

    [Theory]
    [InlineData("print(g.area(5));")]
    [InlineData("import shape as g; print(area(5));")]
    public void QualifiedUnknownAndUnqualifiedExistingImportBothResolve(string code)
    {
        string main = Add("main", code);
        Add("shape", "func area(x) { return x*x; }");
        Apply(Assert.Single(Project().AutoImports(main, code.IndexOf("area", StringComparison.Ordinal))));
        Assert.EndsWith("print(g.area(5));", sources[main]);
        Assert.Equal("25", Run(main));
    }

    [Fact]
    public void CancelledProjectNeverPlansEdits()
    {
        string main = Add("main", "print(one());");
        string module = Add("numbers", "func one() { return 1; }");
        using var cancel = new CancellationTokenSource();
        var project = new SourceNavigation.RefactorProject(sources, cancel.Token);
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => project.AutoImports(main, 6));
        Assert.Throws<OperationCanceledException>(() => project.MoveFunction(module, 5, main));
        Assert.Equal("print(one());", File.ReadAllText(main));
    }

    [Theory]
    [InlineData("func show(shape) { return shape.area(5); }")]
    [InlineData("shape = []; print(shape.area(5));")]
    [InlineData("func area(x) { return x; } print(area(5));")]
    public void ImportCannotReplaceExistingBindings(string code)
    {
        string main = Add("main", code);
        Add("shape", "func area(x) { return x*x; }");
        Assert.Throws<ArgumentException>(() => Project().AutoImports(main, code.IndexOf("area(5)", StringComparison.Ordinal)));
    }

    [Fact]
    public void ImportDoesNotIntroduceCycleOrReadOutOfProjectSources()
    {
        string main = Add("main", "func run() { return area(4); }");
        Add("cycle", "import main; export func area(n) { return n; }");
        string external = Add("outside", "func helper() { return 2; }");
        sources.Remove(external);
        Add("wrapper", "import outside; export func area(n) { return outside.helper(); }");
        Assert.Empty(Project().AutoImports(main, sources[main].IndexOf("area", StringComparison.Ordinal)));
    }

    [Fact]
    public void MoveRewritesLocalAndNamespacedCallsIncludingTestsPreservingRecursionAndShadowFreeAliases()
    {
        string declaration = "export func fact(n) { if (n <= 1) { return 1; } return n * fact(n-1); }";
        string a = Add("src/old", declaration + "\nexport func keep() { return fact(3); }");
        string b = Add("src/numbers", "export func unit() { return 1; }");
        string main = Add("main", "import src.old; import src.numbers as n;\nprint(old.fact(4), old.keep(), n.unit());");
        string test = Add("tests/trip", "import \"../src/old.arcticc\" as lib; print(lib.fact(3), \"lib.fact(9)\");");
        string other = Add("other", "func fact(x) { return x; } print(fact(77));");
        string expected = Run(main);
        ModulePlan plan = Project().MoveFunction(a, 14, b);
        Assert.Equal(4, plan.Changes.Count);
        Apply(plan);
        Assert.DoesNotContain(plan.Changes, edit => edit.Path == other);
        Assert.Contains("return numbers.fact(3);", sources[a]);
        Assert.Contains("print(n.fact(4), old.keep(), n.unit());", sources[main]);
        Assert.Contains("import \"../src/numbers.arcticc\" as numbers;", sources[test]);
        Assert.Contains(declaration, sources[b]);
        Assert.Equal(expected, Run(main));
        Assert.Equal("6,lib.fact(9)", Run(test));
    }

    [Fact]
    public void MovingFunctionRelocatesAliasedHelperImportsWithoutChangingOtherCalls()
    {
        string main = Add("main", "import src.views; print(views.doubleIt(9), views.title());");
        Add("src/math", "export func times(x, y) { return x * y; }");
        string source = Add("src/views", "import math; export func doubleIt(x) { return math.times(x, 2); } " +
            "export func title() { return \"Hello\"; }");
        string target = Add("shared/numbers", "");
        string expected = Run(main);
        Apply(Project().MoveFunction(source, sources[source].IndexOf("doubleIt", StringComparison.Ordinal), target));
        Assert.StartsWith("import \"../src/math.arcticc\" as math;", sources[target]);
        Assert.Contains("numbers.doubleIt(9), views.title()", sources[main]);
        Assert.Equal(expected, Run(main));
    }

    [Fact]
    public void ImportAliasConflictCannotChangeBindings()
    {
        Add("first", "func calc(x) { return x; }");
        Add("second", "func calc(x) { return x + 1; }");
        string source = Add("source", "import first as dep; export func run() { return dep.calc(1); }");
        string target = Add("target", "import second as dep;");
        Assert.Throws<ArgumentException>(() => Project().MoveFunction(source,
            sources[source].IndexOf("run", StringComparison.Ordinal), target));
    }

    [Fact]
    public void MovingSoleExportRedirectsPathAndKeepsImplicitPublicApiOfDestination()
    {
        string a = Add("a", "export func value() { return 7; }");
        string b = Add("src/other", "func oldValue() { return 8; }");
        string main = Add("main", "import \"./a.arcticc\" as a; import src.other as b; print(a.value(), b.oldValue());");
        Apply(Project().MoveFunction(a, 14, b));
        Assert.StartsWith("import \"./src/other.arcticc\" as a;", sources[main]);
        Assert.DoesNotContain("export", sources[b]);
        Assert.Equal("7,8", Run(main));
    }

    [Fact]
    public void MovingSoleExportRedirectsDottedImportsAndRetainsCallerAliases()
    {
        string source = Add("src/old", "export func value() { return 7; }");
        string target = Add("shared/current", "");
        string main = Add("main", "import src.old; ° old.value() ° print(old.value());");
        string caller = Add("caller", "import src.old as oldValue; print(oldValue.value());");
        Apply(Project().MoveFunction(source, 14, target));
        Assert.Equal("import \"./shared/current.arcticc\" as old; ° old.value() ° print(old.value());", sources[main]);
        Assert.Equal("import \"./shared/current.arcticc\" as oldValue; print(oldValue.value());", sources[caller]);
        Assert.Equal("7", Run(main));
        Assert.Equal("7", Run(caller));
    }

    [Fact]
    public void MovingFunctionRefusesCycleThroughQualifiedHelper()
    {
        string source = Add("src/old", "import helper; export func value() { return helper.get(); }");
        string target = Add("src/current", "export func first() { return 7; }");
        Add("src/helper", "import current; export func get() { return current.first(); }");
        string main = Add("main", "import src.old; print(old.value());");
        Assert.Equal("7", Run(main));
        Assert.Throws<LanguageException>(() => Project().MoveFunction(source,
            sources[source].IndexOf("value", StringComparison.Ordinal), target));
        Assert.Equal("7", Run(main));
    }

    [Fact]
    public void MovingFromSlovenianScriptToBlankModuleCopiesDialectAndCreatesExport()
    {
        string a = Add("main", "#jezik sl\nfunc kvadrat(x) { vrni x*x; }\nizpiši(kvadrat(5));");
        string b = Add("src/račun", "");
        Apply(Project().MoveFunction(a, sources[a].IndexOf("kvadrat", StringComparison.Ordinal), b));
        Assert.StartsWith("#jezik sl\nexport func kvadrat", sources[b]);
        Assert.Equal("25", Run(a));
    }

    [Theory]
    [InlineData("n = 1; func work() { return n; }")]
    [InlineData("n = 1; func work() { n = 2; }")]
    [InlineData("func private() {} export func work() {}")]
    [InlineData("func helper() {} func work() { helper(); }")]
    [InlineData("func work() {} func outside() { func work() {} work(); }")]
    [InlineData("func work() {} name = \"work\";")]
    [InlineData("func nested() { func work() {} }")]
    public void RefusesContextDependentMovesAndChangesToImplicitExports(string code)
    {
        string a = Add("a", code);
        string b = Add("b", "");
        Assert.Throws<ArgumentException>(() => Project().MoveFunction(a, code.IndexOf("work", StringComparison.Ordinal), b));
    }

    [Theory]
    [InlineData("import a; func f(a) { return a.x(); }")]
    [InlineData("import a; other = a; print(other.x());")]
    [InlineData("import \"./a.arcticc\"; print(x());")]
    public void RefusesDynamicOrInlineImporters(string caller)
    {
        string a = Add("a", "func x() { return 1; }");
        string b = Add("b", "");
        Add("main", caller);
        Assert.Throws<ArgumentException>(() => Project().MoveFunction(a, 5, b));
    }

    [Fact]
    public void MovingIntoExistingCallableOrNonDeclarationTargetIsRejected()
    {
        string a = Add("a", "func x() { return 1; }");
        string b = Add("b", "export func x() { return 2; }");
        string c = Add("c", "print(1);");
        Assert.Throws<ArgumentException>(() => Project().MoveFunction(a, 5, b));
        Assert.Throws<ArgumentException>(() => Project().MoveFunction(a, 5, c));
    }
}
