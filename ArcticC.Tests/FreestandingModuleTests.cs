using ArcticC.Compiler;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class FreestandingModuleTests
{
    [Fact]
    public void LinksOnePrivateStateInstanceForTwoAliases()
    {
        using var project = new ScratchProject();
        project.Write("state.arcticc", """
            count = 0;
            func Increment(value) { return value + 1; }
            export func Next() {
                count = Increment(count);
                return count;
            }
            """);
        string entry = project.Write("main.arcticc", """
            import "state.arcticc" as print;
            import "./state.arcticc" as ticks;
            count = 62;
            one = print.Next();
            two = ticks.Next();
            print(two);
            ticks();
            """);

        IReadOnlyList<Statement> linked = Link(entry);
        AssignmentStatement[] assignments = linked.OfType<AssignmentStatement>().ToArray();
        Assert.Equal(4, assignments.Length);
        Assert.NotEqual(assignments[0].Name, assignments[1].Name);
        Assert.Equal("count", assignments[1].Name);
        FunctionStatement[] functions = linked.OfType<FunctionStatement>().ToArray();
        Assert.Equal(2, functions.Length);
        Assert.All(assignments.Skip(2), assignment =>
            Assert.Equal(functions[1].Name, Assert.IsType<CallExpression>(assignment.Value).Name));
        AssignmentStatement update = Assert.IsType<AssignmentStatement>(functions[1].Body.Statements[0]);
        Assert.Equal(assignments[0].Name, update.Name);
        Assert.Equal(functions[0].Name, Assert.IsType<CallExpression>(update.Value).Name);
        string assembly = FreestandingEmitter.Emit(linked);
        Assert.Contains("call boot_get_ticks", assembly, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("backend.Hidden()", "module function 'backend.Hidden' is private")]
    [InlineData("backend.state", "module value 'backend.state' is private")]
    [InlineData("backend.Public()", "function 'backend.Public' expects 1 argument(s), got 0")]
    public void ReportsInaccessibleModuleMembersAtTheCallSite(string use, string message)
    {
        using var project = new ScratchProject();
        project.Write("backend.arcticc", "state = 0; func Hidden() { return state; } export func Public(value) { return value; }");
        string entry = project.Write("main.arcticc", $"import \"backend.arcticc\" as backend;\nvalue = {use};");

        LanguageException exception = Assert.Throws<LanguageException>(() => Link(entry));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        Assert.Equal(entry, exception.Span.FilePath);
        Assert.Equal(2, exception.Span.Line);
    }

    [Fact]
    public void ObservesTransitiveSourceFilesAndManifestUsedByDependencyImports()
    {
        using var project = new ScratchProject();
        string manifest = project.Write("arcticc.json", """{"target":"freestanding","dependencies":{"backend":"backend.arcticc"}}""");
        string backend = project.Write("backend.arcticc", """import "runtime.arcticc" as runtime; export func Get() { return runtime.Get(); }""");
        string runtime = project.Write("runtime.arcticc", """import "std:system"; export func Get() { return system.memoryAvailable(); }""");
        string entry = project.Write("main.arcticc", """import "dep:backend" as backend; value = backend.Get();""");
        var files = new List<string>();

        FreestandingModules.ObserveImports(entry, files.Add);

        Assert.Equal([manifest, backend, runtime], files);
        string assembly = FreestandingEmitter.Emit(Link(entry));
        Assert.Contains("call boot_memory_available", assembly, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemLibraryIntrinsicsDoNotRequireVisualLayout()
    {
        using var project = new ScratchProject();
        string entry = project.Write("main.arcticc", """
            import "std:system" as print;
            print(print.uptimeTicks());
            izpisi(print.memoryAvailable());
            izpisi(print.localDate());
            izpisi(print.localTime());
            """);

        string assembly = FreestandingEmitter.Emit(Link(entry));

        Assert.Contains("call boot_get_ticks", assembly, StringComparison.Ordinal);
        Assert.Contains("call boot_memory_available", assembly, StringComparison.Ordinal);
        Assert.Contains("call boot_system_local_date", assembly, StringComparison.Ordinal);
        Assert.Contains("call boot_system_local_time", assembly, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceCheckUsesTheSystemProjectTargetByDefault()
    {
        using var project = new ScratchProject();
        project.Write("arcticc.json", """{"target":"freestanding"}""");
        const string source = """import "std:memory"; value = memory.allocate(0);""";
        string entry = project.Write("main.arcticc", source);

        Assert.Null(SourceCheck.FindError(source, entry));
        Assert.NotNull(SourceCheck.FindError(source, entry, freestanding: false));
    }

    [Fact]
    public void MemoryLibraryAcceptsBuffersAndBindsCheckedOperations()
    {
        using var project = new ScratchProject();
        string entry = project.Write("main.arcticc", """
            import "std:memory";
            capacity = memory.available();
            data = memory.allocate(8);
            if (data != null) {
                izpisi(memory.length(data));
                izpisi(memory.writeByte(data, 0, 255));
                izpisi(memory.copy(data, 1, data, 0, 7));
                izpisi(memory.readByte(data, 1));
                izpisi(memory.release(data));
            }
            """);

        string assembly = FreestandingEmitter.Emit(Link(entry));

        foreach (string operation in new[] { "available", "allocate", "length", "write_byte", "copy", "read_byte", "release" })
            Assert.Contains($"call boot_buffer_{operation}", assembly, StringComparison.Ordinal);
    }

    [Fact]
    public void FileSystemLibraryBindsGuestOperationsInAProjectModule()
    {
        using var project = new ScratchProject();
        project.Write("notes.arcticc", """
            import "std:fs" as disk;
            export func Store() {
                izpisi(disk.available());
                izpisi(disk.makeDirectory("/arhiv"));
                izpisi(disk.writeText("/belezka.txt", "Zapis"));
                izpisi(disk.exists("/belezka.txt"));
                izpisi(disk.isFile("/belezka.txt"));
                izpisi(disk.isDirectory("/arhiv"));
                izpisi(disk.move("/belezka.txt", "/arhiv/belezka.txt"));
                izpisi(disk.readText("/arhiv/belezka.txt"));
                izpisi(disk.entry("/arhiv", 0));
                izpisi(disk.remove("/arhiv/belezka.txt"));
            }
            """);
        string entry = project.Write("main.arcticc", """
            import "./notes.arcticc" as notes;
            notes.Store();
            """);

        string assembly = FreestandingEmitter.Emit(Link(entry));

        foreach (string operation in new[] { "available", "exists", "is_file", "is_directory", "create_directory",
                     "read_text", "write_text", "move", "entry", "delete" })
            Assert.Contains($"call boot_fs_{operation}", assembly, StringComparison.Ordinal);
    }

    private static IReadOnlyList<Statement> Link(string path) =>
        FreestandingModules.Link(Parser.Parse(Lexer.Tokenize(File.ReadAllText(path), path)), path);

    private sealed class ScratchProject : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-freestanding-modules-");

        internal string Write(string name, string text)
        {
            string path = Path.Combine(directory.FullName, name);
            File.WriteAllText(path, text);
            return path;
        }

        public void Dispose() => directory.Delete(recursive: true);
    }
}
