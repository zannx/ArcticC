using System.IO.Compression;
using System.Text;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class ExportCommandTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("arcticc-export-");
    private static readonly string[] RequiredFiles =
        ["index.html", "worker.js", "_framework/dotnet.js", "source.zip", "ArcticC-2.2.1.txt"];

    [Fact]
    public void WasmUsesUnsignedSectionSizesAndOnlyExportsPublicFunctions()
    {
        // Cross the single-byte LEB128 boundary for counts, sizes and function indices.
        string source = string.Concat(Enumerable.Range(0, 130).Select(i => $"func f{i}(x) {{ return x + {i}; }}\n"));
        source += """
            export func step(x: number): number {
                local sum = 0;
                while (x > 0) { sum = sum + f129(x); x = x - 1; }
                if (sum == 0) { return -1; } else { return sum; }
            }
            """;
        string target = FilePath("step.wasm");
        var result = Run("wasm", Source(source), "--output", target);
        Assert.True(result.Exit == 0, result.Error);
        Assert.Contains("Exported wasm", result.Output, StringComparison.Ordinal);
        using var module = new BinaryReader(File.OpenRead(target));
        Assert.Equal("0061736D01000000", Convert.ToHexString(module.ReadBytes(8)));
        foreach (byte expected in new byte[] { 1, 3, 7, 10 })
        {
            Assert.Equal(expected, module.ReadByte());
            int size = module.Read7BitEncodedInt();
            long end = module.BaseStream.Position + size;
            Assert.Equal(expected == 7 ? 1 : 131, module.Read7BitEncodedInt());
            if (expected == 7)
            {
                Assert.Equal("step", module.ReadString());
                Assert.Equal(0, module.ReadByte());
                Assert.Equal(130, module.Read7BitEncodedInt());
                Assert.Equal(end, module.BaseStream.Position);
            }
            module.BaseStream.Position = end;
        }
        Assert.Equal(module.BaseStream.Length, module.BaseStream.Position);
    }

    [Theory]
    [InlineData("")]
    [InlineData("func privateFunction(x) { return x; }")]
    [InlineData("export func a() { return 1; } func a() { return 2; }")]
    [InlineData("export func a(n = 0) { return n; }")]
    [InlineData("export func a(n: string) { return 0; }")]
    [InlineData("export func a(n) { if (n > 0) { return n; } }")]
    [InlineData("export func a(n) { if (n) { return n; } return 0; }")]
    [InlineData("export func a() { x = 1; return x; }")]
    [InlineData("export func a(x) { return x % 2; }")]
    [InlineData("export func a() { return a(1); }")]
    [InlineData("export func a() { return \"text\"; }")]
    [InlineData("import \"std:sqlite\" as db; export func a() { return 1; }")]
    public void InvalidNumericProgramsHaveDiagnosticsAndNoPartialModule(string source)
    {
        string target = FilePath("bad.wasm");
        var result = Run("wasm", Source(source), "-o", target);
        Assert.Equal(1, result.Exit);
        Assert.Contains("main.arcticc:", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void HtmlUsesSourceRelativeImportsAndEscapesData()
    {
        File.WriteAllText(FilePath("labels.arcticc"), """export func title() { return "Žled & <sneg>"; }""");
        string source = Source("""
            import "./labels.arcticc" as labels;
            import "std:page" as page;
            print(page.render(labels.title(), [
                page.table(["Postaja"], [["<script>"]]),
                page.link("Glej", "https://example.org/?a=1&b=2")
            ], "sl"));
            """);
        string target = FilePath("index.html");
        var result = Run("html", source, "-o", target);
        Assert.True(result.Exit == 0, result.Error);
        string html = File.ReadAllText(target);
        Assert.StartsWith("<!doctype html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<h1>Žled &amp; &lt;sneg&gt;</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<td>&lt;script&gt;</td>", html, StringComparison.Ordinal);
        Assert.Contains("a=1&amp;b=2", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void HtmlRejectsPlainTextAndFailedGenerators()
    {
        string target = FilePath("bad.html");
        foreach (string source in new[] { """print("Hello");""", """print("<!doctype html>"); assert(false);""" })
        {
            var result = Run("html", Source(source), "-o", target);
            Assert.Equal(1, result.Exit);
            Assert.Contains("main.arcticc:", result.Error, StringComparison.Ordinal);
            Assert.False(File.Exists(target));
        }
    }

    [Theory]
    [InlineData("wasm")]
    [InlineData("browser")]
    [InlineData("html")]
    public void ExistingOutputsAndSourceItselfAreNeverReplaced(string mode)
    {
        const string program = """print("<!doctype html>");""";
        string source = Source(program);
        string target = FilePath("existing");
        File.WriteAllText(target, "keep");
        foreach (string output in new[] { source, target, folder.FullName })
        {
            var result = Run(mode, source, "-o", output);
            Assert.Equal(2, result.Exit);
            Assert.Contains("already exists", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal("keep", File.ReadAllText(target));
        Assert.Equal(program, File.ReadAllText(source));
    }

    [Theory]
    [InlineData("ArcticC-2.2.1.txt")]
    [InlineData("ArcticC-2.2.0.txt")]
    [InlineData("ArcticC-2.1.0.txt")]
    [InlineData("ArcticC-2.0.0.txt")]
    [InlineData("ArcticC-1.6.0.txt")]
    public void BrowserKeepsRuntimeFilesAndAddsUtf8ProgramExactlyOnce(string marker)
    {
        const string source = """
            import "std:game" as game;
            print("Živjo, 🧊", game.axis(true, false));
            """;
        string[] files = [.. RequiredFiles[..^1], marker];
        string kit = Kit(files);
        byte[] before = File.ReadAllBytes(kit);
        string target = FilePath("app.zip");
        var result = Run("browser", Source(source), "-o", target, "--runtime", kit);
        Assert.True(result.Exit == 0, result.Error);
        Assert.Equal(before, File.ReadAllBytes(kit));
        using var app = ZipFile.OpenRead(target);
        Assert.Equal(RequiredFiles.Length + 1, app.Entries.Count);
        foreach (string name in files.Append("main.arcticc"))
        {
            using var stream = app.GetEntry(name)!.Open();
            using var content = new MemoryStream();
            stream.CopyTo(content);
            Assert.Equal(Encoding.UTF8.GetBytes(name == "main.arcticc" ? source : name), content.ToArray());
        }
    }

    [Theory]
    [InlineData("std:sqlite")]
    [InlineData("std:fs")]
    [InlineData("std:http")]
    [InlineData("./local.arcticc")]
    [InlineData("dep:unavailable")]
    public void BrowserRejectsHostOrExternalModules(string module)
    {
        string target = FilePath("app.zip");
        var result = Run("browser", Source($"import \"{module}\" as lib;"), "-o", target, "--runtime", Kit(RequiredFiles));
        Assert.Equal(1, result.Exit);
        Assert.Contains(module, result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData("main.arcticc")]
    [InlineData("MAIN.ARCTICC")]
    [InlineData("INDEX.HTML")]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("folder\\file.js")]
    [InlineData("drive:file")]
    [InlineData("folder//file")]
    [InlineData("symlink")]
    public void BrowserRejectsUnsafeOrConflictingArchives(string extra)
    {
        string target = FilePath("app.zip");
        string kit = Kit([.. RequiredFiles, extra]);
        var result = Run("browser", Source("print(1);"), "-o", target, "--runtime", kit);
        Assert.Equal(2, result.Exit);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void BrowserRequiresCanonicalNamesForCaseSensitiveHosts()
    {
        string source = Source("print(1);");
        string target = FilePath("app.zip");
        foreach (string required in RequiredFiles)
        {
            string kit = Kit(RequiredFiles.Select(name => name == required ? name.ToUpperInvariant() : name).ToArray());
            var result = Run("browser", source, "-o", target, "--runtime", kit);
            Assert.Equal(2, result.Exit);
            Assert.False(File.Exists(target), required);
        }
    }

    [Fact]
    public void InvalidKitOrOversizeSourceCannotProduceABundle()
    {
        string target = FilePath("bad.zip");
        string source = Source("print(1);");
        string kit = Kit(RequiredFiles[..^1]);
        string[] args = ["browser", source, "-o", target, "--runtime", kit];
        Assert.Equal(2, Run(args).Exit);
        File.WriteAllText(kit, "broken");
        Assert.Equal(2, Run(args).Exit);
        Kit(RequiredFiles);
        Source(new string(' ', ExportCommand.SourceLimit + 1));
        Assert.Equal(1, Run(args).Exit);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void RuntimeOptionOnlyAppliesToBrowser()
    {
        string target = FilePath("bad.wasm");
        var result = Run("wasm", Source("export func a() { return 1; }"), "-o", target, "--runtime", Kit(RequiredFiles));
        Assert.Equal(2, result.Exit);
        Assert.Contains("Usage:", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    private string FilePath(string name) => Path.Combine(folder.FullName, name);

    private string Source(string source)
    {
        string path = FilePath("main.arcticc");
        File.WriteAllText(path, source);
        return path;
    }

    // A structural fixture only. verify.py can also package the actual built kit.
    private string Kit(string[] names)
    {
        string kit = FilePath("runtime.zip");
        using var stream = File.Create(kit);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (string name in names)
        {
            var entry = zip.CreateEntry(name);
            if (name == "symlink")
                entry.ExternalAttributes = 0xa000 << 16;
            using var content = entry.Open();
            content.Write(Encoding.UTF8.GetBytes(name));
        }
        return kit;
    }

    private static (int Exit, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = Program.Run(["export", .. args], TextReader.Null, output, error, false);
        return (exit, output.ToString(), error.ToString());
    }

    public void Dispose() => folder.Delete(recursive: true);
}
