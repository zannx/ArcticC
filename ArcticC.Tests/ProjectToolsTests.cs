namespace ArcticC.Tests;

public sealed class ProjectToolsTests
{
    [Fact]
    public void DependenciesResolveRelativeToTheImportingProject()
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("app/arcticc.json", """
            {
                "dependencies": {
                    "bridge": "../bridge/main.arcticc",
                    "value": "value.arcticc"
                }
            }
            """);
        scratch.Write("app/value.arcticc", "func number() { return 100; }");
        scratch.Write("bridge/arcticc.json", """
            { "dependencies": { "value": "value.arcticc" } }
            """);
        scratch.Write("bridge/value.arcticc", "func number() { return 7; }");
        scratch.Write("bridge/main.arcticc", """
            import "dep:value" as values;
            func answer() { return values.number(); }
            """);
        string entry = scratch.Write("app/src/main.arcticc", """
            import "dep:bridge" as bridge;
            import "dep:value" as local;
            izpisi(bridge.answer() + local.number());
            """);

        var result = Run("run", entry);

        Assert.Equal(0, result.Code);
        Assert.Equal("107", result.Output);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("{", "arcticc.json")]
    [InlineData("""{"dependencies":{"value":"a.arcticc","value":"b.arcticc"}}""", "value")]
    [InlineData("""{"dependencies":{"other":"value.arcticc"}}""", "value")]
    [InlineData("""{"dependencies":{"value":"\uD800.arcticc"}}""", "arcticc.json")]
    public void InvalidProjectDependenciesGetImportDiagnostics(string manifest, string message)
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("arcticc.json", manifest);
        string entry = scratch.Write("main.arcticc", """import "dep:value";""");

        var result = Run("run", entry);

        Assert.Equal(1, result.Code);
        Assert.StartsWith($"{entry}:1:1:", result.Error, StringComparison.Ordinal);
        Assert.Contains(message, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void TestDiscoversScriptsRecursivelyAndContinuesAfterAFailure()
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("arcticc.json", """{"dependencies":{"helper":"lib/helper.arcticc"}}""");
        scratch.Write("lib/helper.arcticc", "func answer() { return 42; }");
        scratch.Write("tests/a.test.arcticc", """izpisi("failure context"); assert(false);""");
        scratch.Write("tests/nested/b.test.arcticc", """
            import "dep:helper" as helper;
            assert(helper.answer() == 42);
            assert(preberi() == null);
            """);
        scratch.Write("tests/helper.arcticc", """izpisi("not a test"); assert(false);""");

        var result = Run("test", Path.Combine(scratch.Path, "tests"));

        Assert.Equal(1, result.Code);
        Assert.Contains("FAIL", result.Output);
        Assert.Contains("a.test.arcticc", result.Output);
        Assert.Contains("PASS", result.Output);
        Assert.Contains("b.test.arcticc", result.Output);
        Assert.Contains("1 passed, 1 failed, 2 total", result.Output);
        Assert.Contains("Assertion failed", result.Error);
        Assert.Contains("failure context", result.Error);
        Assert.DoesNotContain("not a test", result.Error);
    }

    [Fact]
    public void FormatCheckAndRewritePreserveCommentsLiteralsAndExecution()
    {
        using var scratch = new ProjectDirectory();
        const string source = """
            ° keep { ; } and "quotes" °
            func sum(a,b){s=0;for(i=0;i<2;i=i+1){s=s+a+b;}return s;}
            if(sum(1,2)==6){izpisi("literal ° { ; } \"");}else{izpisi('!');}
            """;
        string file = scratch.Write("nested/main.arcticc", source);
        var before = Run("run", file);
        Assert.Equal(0, before.Code);

        Assert.Equal(1, Run("fmt", "--check", scratch.Path).Code);
        Assert.Equal(source, File.ReadAllText(file));

        var formatted = Run("fmt", scratch.Path);
        Assert.Equal(0, formatted.Code);
        Assert.Empty(formatted.Error);
        string text = File.ReadAllText(file);
        Assert.Contains("""° keep { ; } and "quotes" °""", text);
        Assert.Contains("""izpisi("literal ° { ; } \"");""", text);
        Assert.Contains("func sum(a, b) {", text);
        Assert.Contains("    for (i = 0; i < 2; i = i + 1) {", text);
        Assert.Contains("} else {", text);
        Assert.Equal(before, Run("run", file));
        Assert.Equal(0, Run("fmt", "--check", scratch.Path).Code);
        Assert.Equal(text, File.ReadAllText(file));
    }

    [Fact]
    public void FormattingPreservesSlovenianOptInAndImportsKeepTheirOwnKeywordMode()
    {
        using var scratch = new ProjectDirectory();
        scratch.Write("plain.arcticc", "če = 40; func vrednost() { return če; }");
        scratch.Write("sl.arcticc", "#jezik sl\nfunc vrednost() { vrni 2; }");
        string file = scratch.Write("main.arcticc", """
            #jezik sl
            uvozi "./plain.arcticc" kot navadno;
            import "./sl.arcticc" as slovensko;
            če(ne neres){izpisi(navadno.vrednost()+slovensko.vrednost());}
            """);
        var before = Run("run", file);
        Assert.Equal((0, "42", ""), before);

        var formatted = Run("fmt", file);
        Assert.Equal(0, formatted.Code);
        Assert.Empty(formatted.Error);
        string text = File.ReadAllText(file).ReplaceLineEndings("\n");
        Assert.StartsWith("#jezik sl\n", text);
        Assert.Contains("če (ne neres) {", text);
        Assert.Equal(before, Run("run", file));
        Assert.Equal(0, Run("fmt", "--check", file).Code);
    }

    [Fact]
    public void FormatRejectsInvalidSourceWithoutRewritingIt()
    {
        using var scratch = new ProjectDirectory();
        const string source = "func bad() {";
        string file = scratch.Write("broken.arcticc", source);

        var result = Run("fmt", file);

        Assert.Equal(1, result.Code);
        Assert.Contains(file, result.Error);
        Assert.Equal(source, File.ReadAllText(file));
    }

    [Fact]
    public void FormatPreservesUtf8BomAndWindowsLineEndings()
    {
        using var scratch = new ProjectDirectory();
        const string comment = "° Večvrstični\r\nkomentar °";
        string file = scratch.Write("sample.arcticc", "");
        var encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(
            file,
            comment + "\r\nswitch(2){case 2:izpisi(-3);fallthrough;default:izpisi('!');}\r\n",
            encoding);

        var result = Run("fmt", file);

        Assert.Equal(0, result.Code);
        Assert.Empty(result.Error);
        Assert.True(File.ReadAllBytes(file).AsSpan().StartsWith(encoding.GetPreamble()));
        string text = File.ReadAllText(file);
        Assert.Contains(comment, text);
        Assert.DoesNotContain('\n', text.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.Equal("-3!", Run("run", file).Output);
        Assert.Equal(0, Run("fmt", "--check", file).Code);
    }

    private static (int Code, string Output, string Error) Run(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = Program.Run(arguments, TextReader.Null, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private sealed class ProjectDirectory : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-project-tests-");

        public string Path => _root.FullName;

        public string Write(string relativePath, string content)
        {
            string path = System.IO.Path.Combine(Path, relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
