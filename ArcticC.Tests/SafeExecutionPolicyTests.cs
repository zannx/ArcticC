using System.Diagnostics;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class SafeExecutionPolicyTests : IDisposable
{
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("arcticc-safe-");
    private readonly string root;
    private static readonly SourceSpan Site = new(3, 5);

    public SafeExecutionPolicyTests()
    {
        root = scratch.CreateSubdirectory("project").FullName;
    }

    public void Dispose() => scratch.Delete(recursive: true);

    private static string Execute(string source, params string[] arguments)
    {
        using var output = new StringWriter();
        new Interpreter(output, TextReader.Null, arguments).Execute(Parser.Parse(Lexer.Tokenize(source)));
        return output.ToString();
    }

    [Fact]
    public void RelativePathsUseProjectRootAndRestoreHostContext()
    {
        string cwd = Directory.GetCurrentDirectory();
        File.WriteAllText(Path.Combine(root, "data.txt"), "Živjo");
        using (SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false))
        {
            Assert.Equal(root + "Živjo", Execute("""
                import "std:fs" as fs;
                print(fs.currentDirectory());
                assert(fs.isDirectory("."));
                assert(fs.isFile("./data.txt"));
                assert(len(fs.entries(".")) == 1);
                assert(fs.glob(".", "**/*.txt")[0] == "data.txt");
                assert(fs.readText("missing.txt").missing);
                print(fs.readText("data.txt").text);
                """));
            Assert.Contains("--allow-write", Assert.Throws<LanguageException>(
                () => Execute("""__fs_writeText(args()[0], "no");""", "blocked")).Message);
            Assert.Contains("--allow-write", Assert.Throws<LanguageException>(
                () => Execute("""__stdlib("fs.makeDirectory", ["blocked"]);""")).Message);
            Assert.False(Path.Exists(Path.Combine(root, "blocked")));
        }
        Assert.Null(SafeExecutionPolicy.ProjectRoot);
        Assert.Equal(cwd, Directory.GetCurrentDirectory());
    }

    [Fact]
    public void GrantedWritesStayUnderTheProjectAndCannotStageBesideItsRoot()
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false);
        Execute("""
            import "std:fs" as fs;
            assert(fs.makeDirectory("out"));
            assert(fs.writeText("out/file", "first").ok);
            assert(fs.writeText("out/file", "second").ok);
            """);
        Assert.Equal("second", File.ReadAllText(Path.Combine(root, "out", "file")));
        foreach (string path in new[] { ".", "..", "out/../../secret", root + "-sibling/file" })
            Assert.Throws<LanguageException>(() => Execute("""__fs_writeText(args()[0], "no");""", path));
        Assert.False(File.Exists(Path.Combine(scratch.FullName, "secret")));
        Assert.Empty(scratch.GetFiles("*.tmp"));
    }

    [Theory]
    [InlineData("__fs_readText(args()[0]);")]
    [InlineData("__stdlib(\"fs.isFile\", [args()[0]]);")]
    [InlineData("__stdlib(\"fs.isDirectory\", [args()[0]]);")]
    [InlineData("__stdlib(\"fs.entries\", [args()[0]]);")]
    [InlineData("__stdlib(\"fs.makeDirectory\", [args()[0]]);")]
    [InlineData("__stdlib(\"fs.glob\", [args()[0], \"**\"]);")]
    public void EveryFilePrimitiveRejectsEscapes(string source)
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: true);
        var exception = Assert.Throws<LanguageException>(() => Execute(source, "../other"));
        Assert.Contains("outside the project", exception.Message);
    }

    [Theory]
    [InlineData(@"\\server\share\file")]
    [InlineData(@"\\?\C:\file")]
    [InlineData(@"\\.\pipe\file")]
    [InlineData("//server/share/file")]
    [InlineData("C:relative")]
    [InlineData("file:stream")]
    [InlineData("folder/NUL.LOG")]
    [InlineData("CONOUT$")]
    [InlineData("COM¹")]
    [InlineData("folder/.. /escape")]
    public void DeniesDevicesAndAmbiguousNames(string path)
    {
        Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ResolveEntry(path, Site));
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: true);
        var exception = Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ResolvePath(path, Site));
        Assert.Equal(Site, exception.Span);
    }

    [Fact]
    public void DirectoryEntriesPreferMainAndRetainTheChosenProjectRoot()
    {
        string source = Directory.CreateDirectory(Path.Combine(root, "src")).FullName;
        string split = Path.Combine(source, "main.arcticc");
        File.WriteAllText(split, "print(2);");
        Assert.Equal((root, split), SafeExecutionPolicy.ResolveEntry(root, Site));
        Assert.Equal((source, split), SafeExecutionPolicy.ResolveEntry(split, Site));
        string flat = Path.Combine(root, "main.arcticc");
        File.WriteAllText(flat, "print(1);");
        Assert.Equal((root, flat), SafeExecutionPolicy.ResolveEntry(root, Site));
    }

    [Theory]
    [InlineData("net.resolve")]
    [InlineData("net.exchange")]
    [InlineData("http.get")]
    [InlineData("http.post")]
    [InlineData("http.serveOnce")]
    [InlineData("http.serve")]
    public void DynamicOperationsAreCheckedBeforeDispatch(string operation)
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false);
        Assert.Contains("--allow-network", Assert.Throws<LanguageException>(
            () => Execute("__stdlib(args()[0], []);", operation)).Message);
        Assert.Equal("number", Execute("""print(__stdlib("http.valueType", [1]));"""));
    }

    [Fact]
    public void OptingIntoNetworkDoesNotGrantDatabaseOrWriteAccess()
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: true);
        Assert.Equal("127.0.0.1", Execute("""print(__stdlib("net.resolve", ["127.0.0.1"])[0]);"""));
        Assert.Throws<LanguageException>(() => Execute("""__fs_writeText("blocked", "no");"""));
        using var inner = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: true);
        Assert.Contains("SQLite", Assert.Throws<LanguageException>(() => Execute("""
            __stdlib("sqlite.tryQuery", ["test.db", "SELECT 1", []]);
            """)).Message);
    }

    [Fact]
    public void WorkersInheritAccessAndShareTheWriteBudget()
    {
        const string worker = """
            import "std:async" as tasks;
            func write(value) { return __fs_writeText(value, "x"); }
            tasks.join(tasks.spawn("write", args()[0]));
            """;
        string destination = Path.Combine(root, "result");
        using (SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false))
            Assert.Contains("--allow-write", Assert.Throws<LanguageException>(() => Execute(worker, destination)).Message);
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false);
        SafeExecutionPolicy.ReserveWrite(16 * 1024 * 1024, Site);
        SafeExecutionPolicy.ReserveWrite(16 * 1024 * 1024, Site);
        Assert.Contains("32 MiB", Assert.Throws<LanguageException>(() => Execute(worker, destination)).Message);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task NestedScopesDoNotLeakPermissionsOrResetTheParentsReadBudget()
    {
        string path = Path.Combine(root, "data");
        using (var stream = File.Create(path))
            stream.SetLength(4 * 1024 * 1024);
        using var outer = SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false);
        for (int i = 0; i < 8; i++)
            Assert.Equal(4 * 1024 * 1024, SafeExecutionPolicy.ReadBytes(path, Site).Length);

        await Task.Run(() =>
        {
            using (SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false))
                Execute("""__fs_writeText("inner", "ok");""");
            Assert.Throws<LanguageException>(() => Execute("""__fs_writeText("inner", "no");"""));
        });
        Assert.Equal("ok", File.ReadAllText(Path.Combine(root, "inner")));
        Assert.Contains("32 MiB", Assert.Throws<LanguageException>(() => Execute("""__fs_readText("inner");""")).Message);
    }

    [Fact]
    public void RejectsExcessiveFileSizesAndCountsBeforeWritingOrReading()
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false);
        string path = Path.Combine(root, "large.arcticc");
        using (var stream = File.Create(path))
            stream.SetLength(16 * 1024 * 1024 + 1);
        Assert.Contains("4 MiB", Assert.Throws<LanguageException>(() => Execute("""import "large.arcticc";""")).Message);
        Assert.Contains("16 MiB", Assert.Throws<LanguageException>(() => Execute("""__fs_readText("large.arcticc");""")).Message);
        Assert.Contains("16 MiB", Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ReserveWrite(16 * 1024 * 1024 + 1, Site)).Message);
        for (int i = 0; i < 1024; i++)
            SafeExecutionPolicy.ReserveWrite(0, Site);
        Assert.Contains("1024", Assert.Throws<LanguageException>(() => Execute("""__stdlib("fs.makeDirectory", ["blocked"]);""")).Message);
        Assert.False(Directory.Exists(Path.Combine(root, "blocked")));
    }

    [Fact]
    public void ImportsAllowLocalParentsAndInstalledPackagesButRejectExternalDependencies()
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false);
        string source = Directory.CreateDirectory(Path.Combine(root, "src")).FullName;
        string package = Directory.CreateDirectory(Path.Combine(root, ".arcticc", "packages", "test", "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(source, "inner.arcticc"), """import "../shared.arcticc"; import "dep:test";""");
        File.WriteAllText(Path.Combine(root, "shared.arcticc"), """print("local");""");
        File.WriteAllText(Path.Combine(package, "lib.arcticc"), """print("package");""");
        File.WriteAllText(Path.Combine(root, "arcticc.json"), """
            {"packages":{"test":"1.0.0"},"dependencies":{"external":"../other.arcticc"}}
            """);
        Assert.Equal("localpackage", Execute("""import "src/inner.arcticc";"""));
        Assert.Contains("outside the project", Assert.Throws<LanguageException>(() => Execute("""import "dep:external";""")).Message);
        File.WriteAllText(Path.Combine(source, "inner.arcticc"), """import "../../other.arcticc";""");
        Assert.Contains("outside the project", Assert.Throws<LanguageException>(() => Execute("""import "src/inner.arcticc";""")).Message);
    }

    [Fact]
    public void ManifestSearchNeverProbesParentAndImportObserversOnlySeeAllowedPaths()
    {
        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: false, allowNetwork: false);
        var probed = new List<string>();
        var observed = new List<string>();
        var program = Parser.Parse(Lexer.Tokenize("""import "dep:missing";"""));
        Assert.Throws<LanguageException>(() => ModuleLoader.Expand(program, null,
            manifestExists: path => { probed.Add(path); return false; }));
        Assert.Equal(Path.Combine(root, "arcticc.json"), Assert.Single(probed));
        program = Parser.Parse(Lexer.Tokenize("""import "../other.arcticc";"""));
        Assert.Throws<LanguageException>(() => ModuleLoader.Expand(program, null, observeFile: observed.Add,
            readSourceModule: path => throw new InvalidOperationException(path)));
        Assert.Empty(observed);
    }

    [Fact]
    public void LinksCannotBypassReadWriteGlobOrImportChecks()
    {
        string outside = scratch.CreateSubdirectory("outside").FullName;
        File.WriteAllText(Path.Combine(outside, "file.arcticc"), """print("secret");""");
        string link = Path.Combine(root, "src");
        if (OperatingSystem.IsWindows())
        {
            // A junction works even on Windows hosts without symlink privileges.
            RunFixture(Path.Combine(Environment.SystemDirectory, "cmd.exe"), @"/d /c mklink /J project\src outside");
        }
        else
            Directory.CreateSymbolicLink(link, outside);
        try
        {
            Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ResolveEntry(root, Site));
            Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ResolveEntry(link, Site));
            Assert.Throws<LanguageException>(() => SafeExecutionPolicy.ResolveEntry(Path.Combine(link, "file.arcticc"), Site));
            File.WriteAllText(Path.Combine(root, "arcticc.json"), """{"dependencies":{"dep":"src/file.arcticc"}}""");
            using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false);
            Assert.Throws<LanguageException>(() => Execute("""import "src/file.arcticc";"""));
            Assert.Throws<LanguageException>(() => Execute("""import "dep:dep";"""));
            Assert.Throws<LanguageException>(() => Execute("""__fs_readText("src/file.arcticc");"""));
            Assert.Throws<LanguageException>(() => Execute("""__fs_writeText("src/new", "no");"""));
            Assert.Throws<LanguageException>(() => Execute("""__stdlib("fs.glob", ["src", "**"]);"""));
            Assert.Equal("0", Execute("""print(len(__stdlib("fs.glob", [".", "**/*.arcticc"])));"""));
            Assert.False(File.Exists(Path.Combine(outside, "new")));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void HardLinkedSourceAndDataAreRejected()
    {
        File.WriteAllText(Path.Combine(scratch.FullName, "outside"), """print("secret");""");
        if (OperatingSystem.IsWindows())
            RunFixture(Path.Combine(Environment.SystemDirectory, "cmd.exe"), @"/d /c mklink /H project\link.arcticc outside");
        else
            RunFixture("/bin/ln", "outside project/link.arcticc");

        using var policy = SafeExecutionPolicy.Enter(root, allowWrite: true, allowNetwork: false);
        Assert.Throws<LanguageException>(() => Execute("""import "link.arcticc";"""));
        Assert.Throws<LanguageException>(() => Execute("""__fs_readText("link.arcticc");"""));
        Assert.Throws<LanguageException>(() => Execute("""__fs_writeText("link.arcticc", "no");"""));
    }

    private void RunFixture(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = scratch.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        Assert.True(process.WaitForExit(5000));
        Assert.Equal(0, process.ExitCode);
    }
}
