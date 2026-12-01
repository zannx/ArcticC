namespace ArcticC.Tests;

public sealed class ModuleTests
{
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
    public void ReportsCycleIncludingTheEntryFileAtTheImportSite()
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """import "other.arcticc";""");
        string otherPath = files.Write("other.arcticc", """import "./main.arcticc";""");

        var result = Run(["run", entryPath]);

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
    [InlineData("value = 1", "1:10", "Expected ';'")]
    [InlineData("func broken() {\nizpisi(missing);\n}", "2:8", "Unknown variable")]
    [InlineData("@", "1:1", "Unsupported character")]
    public void AttributesErrorsToTheImportedFile(string library, string position, string message)
    {
        using var files = new SourceFiles();
        string entryPath = files.Write("main.arcticc", """import "library.arcticc"; broken();""");
        string libraryPath = files.Write("library.arcticc", library);

        var result = Run(["run", entryPath]);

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
