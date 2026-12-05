using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class VisualEventSourceTests
{
    private const string SourcePath = "main.arcticc";

    [Fact]
    public void LinkedButtonJumpsToItsExistingHandlerWithoutChangingSource()
    {
        const string source = "° Code behind °\r\n\r\nfunc SayHello(input) { return input; }\r\n";

        VisualEventEdit result = VisualEventSource.Prepare(source, SourcePath, "SayHello", new HashSet<string> { "SayHello" });

        Assert.Equal("SayHello", result.Name);
        Assert.Same(source, result.Source);
        Assert.Equal(3, result.Line);
    }

    [Fact]
    public void FreestandingButtonUsesItsImportedApplicationSourceAndChecksNamesAcrossTheProject()
    {
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("arcticc-application-event-");
        try
        {
            string entryPath = Path.Combine(scratch.FullName, "main.arcticc");
            string appDirectory = scratch.CreateSubdirectory(Path.Combine("ui", "apps", "notes")).FullName;
            string layout = Path.Combine(appDirectory, "notes.arcticui");
            string appSource = Path.ChangeExtension(layout, ".arcticc");
            File.WriteAllText(appSource, "func Save(input) { return input; }");
            const string entry = """
                import "ui/apps/notes/notes.arcticc";
                func ButtonClick(input) { return input; }
                """;
            const string openEditor = "° In-memory edit °\nfunc Save(input) { return input; }";

            Assert.Equal(appSource, VisualEventSource.FreestandingSourcePath(layout, entryPath, entry, "Save"));
            Assert.Equal(entryPath, VisualEventSource.FreestandingSourcePath(layout, entryPath, entry, "ButtonClick"));
            Assert.Equal(entryPath, VisualEventSource.FreestandingSourcePath(layout, entryPath,
                "import \"ui/apps/notes/notes.arcticc\" as notes;", null));

            var handlers = new HashSet<string> { "Save" };
            VisualEventEdit existing = VisualEventSource.Prepare(openEditor, appSource, "Save", handlers,
                freestanding: true, entry: (entryPath, entry));
            Assert.Equal(2, existing.Line);
            Assert.Same(openEditor, existing.Source);

            VisualEventEdit generated = VisualEventSource.Prepare(openEditor, appSource, null, handlers,
                freestanding: true, entry: (entryPath, entry));
            Assert.Equal("ButtonClick2", generated.Name);
            Assert.Contains("func ButtonClick2(input)", generated.Source, StringComparison.Ordinal);
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    [Fact]
    public void FreestandingEventBindingRespectsCompilerLibraryAliases()
    {
        const string source = "import \"std:memory\";\nimport \"std:system\" as ButtonClick;\n";

        VisualEventEdit result = VisualEventSource.Prepare(source, SourcePath, null, new HashSet<string>(), freestanding: true);

        Assert.Equal("ButtonClick2", result.Name);
        Assert.Contains("return input;", result.Source, StringComparison.Ordinal);
        Assert.Throws<LanguageException>(() =>
            VisualEventSource.Prepare(source, SourcePath, "memory", new HashSet<string>(), freestanding: true));
    }

    [Fact]
    public void DocumentEventsCanReceiveTheCurrentTextPathAndTab()
    {
        var handlers = new HashSet<string>();
        VisualEventEdit generated = VisualEventSource.Prepare(string.Empty, SourcePath, null, handlers,
            freestanding: true, documentTabs: true);
        Assert.Contains("(input, path, tab)", generated.Source, StringComparison.Ordinal);
        Assert.Same(generated.Source, VisualEventSource.Prepare(generated.Source, SourcePath, generated.Name, handlers,
            freestanding: true, documentTabs: true).Source);

        const string existing = "func Shrani(input) { return input; }";
        Assert.Same(existing, VisualEventSource.Prepare(existing, SourcePath, "Shrani", handlers,
            freestanding: true, documentTabs: true).Source);
    }

    [Fact]
    public void DocumentSaveStubsReportFailureUntilTheyCanPersistTheDocument()
    {
        var handlers = new HashSet<string> { "Shrani" };
        VisualEventEdit generated = VisualEventSource.Prepare("#jezik sl\n", SourcePath, "Shrani", handlers,
            freestanding: true, documentTabs: true, documentSave: true);
        Assert.Contains("func Shrani(input, path, tab)", generated.Source, StringComparison.Ordinal);
        Assert.Contains("vrni neres;", generated.Source, StringComparison.Ordinal);
        Assert.Throws<LanguageException>(() => VisualEventSource.Prepare("func Shrani(input) { return true; }", SourcePath,
            "Shrani", handlers, freestanding: true, documentTabs: true, documentSave: true));
    }

    [Fact]
    public void UnlinkedButtonAvoidsScopeAndLayoutNamesAndCreatesRunnableCode()
    {
        const string source = "import \"std:math\" as ButtonClick;\nButtonClick2 = 1;\nif (false) { func ButtonClick3(input) { return input; } }\n";

        VisualEventEdit result = VisualEventSource.Prepare(source, SourcePath, null, new HashSet<string> { "ButtonClick4" });

        Assert.Equal("ButtonClick5", result.Name);
        Assert.Equal(6, result.Line);
        Assert.StartsWith(source, result.Source, StringComparison.Ordinal);
        Assert.Contains("    return \"Klik: \" + input;\n", result.Source, StringComparison.Ordinal);
        var program = Parser.Parse(Lexer.Tokenize(result.Source, SourcePath));
        FunctionStatement handler = Assert.Single(program.OfType<FunctionStatement>());
        Assert.Equal("Klik: Jure", Interpreter.InvokeVisualHandler(program, SourcePath, handler, "Jure", CancellationToken.None));
    }

    [Fact]
    public void MissingLinkedHandlerKeepsItsNameAndUsesSlovenianDialectAndSourceNewlines()
    {
        const string source = "#jezik sl\r\n° Last line without a newline. °";

        VisualEventEdit result = VisualEventSource.Prepare(source, SourcePath, "Pozdravi", new HashSet<string> { "Pozdravi" });

        Assert.Equal("Pozdravi", result.Name);
        Assert.Equal(5, result.Line);
        Assert.Equal(source + "\r\n\r\nfunc Pozdravi(input) {\r\n    vrni \"Klik: \" + input;\r\n}\r\n", result.Source);
    }

    [Theory]
    [InlineData("func dogodek() { return \"\"; }")]
    [InlineData("func dogodek(input) { return input; }\nfunc dogodek(other) { return other; }")]
    [InlineData("dogodek = 1;")]
    [InlineData("func dogodek(input) { return input }")]
    public void RefusesInvalidSourceOrConflictingLinkedHandler(string source)
    {
        Assert.Throws<LanguageException>(() => VisualEventSource.Prepare(source, SourcePath, "dogodek", new HashSet<string>()));
    }

    [Theory]
    [InlineData("izpisi")]
    [InlineData("return")]
    [InlineData("vrni")]
    [InlineData("module.name")]
    [InlineData("first second")]
    public void RefusesIllegalNamesInTheCurrentDialect(string name)
    {
        Assert.Throws<LanguageException>(() => VisualEventSource.Prepare("#jezik sl\n", SourcePath, name, new HashSet<string>()));
    }
}
