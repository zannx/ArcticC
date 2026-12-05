namespace ArcticC.Tests;

public sealed class ModuleTests
{
    private const string ExplicitExportsModule = """
        import "std:math" as nested;
        export = 10;
        type Counter { value; }
        func next(amount) { export = export + amount; return Counter(export); }
        export func add(amount) { return next(amount).value; }
        """;

    private const string TypeOnlyExportsModule = """
        export type Point { x; y; }
        type Hidden { value; }
        """;

    [Fact]
    public void BundledMathLoadsOnceAndProvidesReusableFunctions()
    {
        const string source = """
            import "std:math";
            import "std:math";
            izpisi(min(7, 4));
            izpisi(max(7, 4));
            izpisi(clamp(12, 10, 0));
            izpisi(lerp(2, 4, 2));
            izpisi(sin(toRadians(90)));
            izpisi(toDegrees(pi()));
            """;

        var result = Run(["run", "-"], source);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("471061180", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void LocalImportsResolveRelativeToEachFileAndAreExecutedOnce()
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """
            izpisi("before|");
            import "./lib/outer.arcticc";
            import "./lib/../shared.arcticc";
            izpisi(doubledAfterOffset(3));
            """);
        files.Write("lib/outer.arcticc", """
            import "../shared.arcticc";
            func doubledAfterOffset(value) { return offset(value) * 2; }
            """);
        files.Write("shared.arcticc", """
            izpisi("loaded|");
            func offset(value) { return value + 1; }
            """);

        var result = Run(["run", entryPath]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("before|loaded|8", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void ExportedFunctionsCanUsePrivateDefinitionsAndShareModuleState()
    {
        using var files = new SourceFiles();
        files.Write("counter.arcticc", ExplicitExportsModule);
        string entryPath = files.Write("main.arcticc", """
            import "counter.arcticc" as one;
            import "./counter.arcticc" as two;
            izpisi(one.add(2) + "|" + two.add(3));
            """);

        var result = Run(["run", entryPath]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("12|15", result.Output);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("one.next(izpisi(\"wrong\"))", "Module callable 'next' is private.")]
    [InlineData("one.Counter(izpisi(\"wrong\"))", "Module callable 'Counter' is private.")]
    [InlineData("one.export", "Module value 'export' is private.")]
    [InlineData("one.nested", "Module value 'nested' is private.")]
    public void ExplicitExportsProtectOtherModuleMembers(string expression, string diagnostic)
    {
        using var files = new SourceFiles();
        files.Write("counter.arcticc", ExplicitExportsModule);
        string entryPath = files.Write("main.arcticc", $$"""
            import "counter.arcticc" as one;
            izpisi({{expression}});
            """);

        var result = Run(["run", entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains($"{entryPath}:2:", result.Error, StringComparison.Ordinal);
        Assert.Contains(diagnostic, result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("one.Point(2, 3).x", "2", null)]
    [InlineData("one.Hidden(izpisi(\"wrong\"))", "", "Module callable 'Hidden' is private.")]
    public void TypeOnlyExportsActivateExplicitVisibility(string expression, string output, string? diagnostic)
    {
        using var files = new SourceFiles();
        files.Write("point.arcticc", TypeOnlyExportsModule);
        string entryPath = files.Write("main.arcticc", $$"""
            import "point.arcticc" as one;
            izpisi({{expression}});
            """);

        var result = Run(["run", entryPath]);

        Assert.Equal(diagnostic is null ? 0 : 1, result.ExitCode);
        Assert.Equal(output, result.Output);
        if (diagnostic is null)
            Assert.Empty(result.Error);
        else
            Assert.Contains(diagnostic, result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("run", ExplicitExportsModule)]
    [InlineData("compile", ExplicitExportsModule)]
    [InlineData("check", ExplicitExportsModule)]
    [InlineData("run", TypeOnlyExportsModule)]
    [InlineData("compile", TypeOnlyExportsModule)]
    public void ReportsAnExplicitExportsImportWithoutAliasAtItsSourceLocation(string command, string module)
    {
        using var files = new SourceFiles();
        files.Write("counter.arcticc", module);
        string entryPath = files.Write("main.arcticc", "\nimport \"counter.arcticc\";");

        var result = Run([command, entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains($"{entryPath}:2:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains("requires an alias (use 'as')", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("check")]
    public void ReportsCycleIncludingTheEntryFileAtTheImportSite(string command)
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """import "other.arcticc";""");
        string otherPath = files.Write("other.arcticc", """import "./main.arcticc";""");

        var result = Run([command, entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains($"{otherPath}:1:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains("circular", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("missing.arcticc")]
    [InlineData("std:unknown")]
    public void ReportsUnresolvableImportAtItsSourceLocation(string path)
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", $"\nimport \"{path}\";");

        var result = Run(["run", entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains($"{entryPath}:2:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains(path, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsImportsOfExistingFilesWithTheWrongExtension()
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """import "other.txt";""");
        files.Write("other.txt", """izpisi("unexpected");""");

        var result = Run(["run", entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("other.txt", result.Error, StringComparison.Ordinal);
        Assert.Contains(".arcticc", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("run", "value = 1", "1:10", "Expected ';'")]
    [InlineData("run", "func broken() {\nizpisi(missing);\n}", "2:8", "Unknown variable")]
    [InlineData("run", "@", "1:1", "Unsupported character")]
    [InlineData("check", "\nvalue = 1", "2:10", "Expected ';'")]
    public void AttributesErrorsToTheImportedFile(string command, string library, string position, string message)
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """import "library.arcticc"; broken();""");
        string libraryPath = files.Write("library.arcticc", library);

        var result = Run([command, entryPath]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains($"{libraryPath}:{position}:", result.Error, StringComparison.Ordinal);
        Assert.Contains(message, result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AstShowsImportWithoutLoadingFiles()
    {
        var result = Run(["ast", "-"], """import "missing.arcticc";""");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Import \"missing.arcticc\"", result.Output, StringComparison.Ordinal);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("""func library() { import "std:math"; }""")]
    [InlineData("""import "";""")]
    [InlineData("""import 123;""")]
    public void RejectsImportsWithInvalidSyntax(string source)
    {
        var result = Run(["ast", "-"], source);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("<stdin>:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains("import", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    private static (int ExitCode, string Output, string Error) Run(string[] args, string source = "")
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(args, input, output, error, false);
        return (exitCode, output.ToString(), error.ToString());
    }

    private sealed class SourceFiles : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-import-tests-");

        public string Write(string relativePath, string content)
        {
            string path = Path.Combine(_root.FullName, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
