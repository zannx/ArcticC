using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed partial class NativeCompilerTests
{
    [Fact]
    public void IncrementalOptionRejectsDuplicatesAndFreestandingTargets()
    {
        var repeated = Compile("main.arcticc", "--incremental", "--incremental");
        Assert.Equal(2, repeated.ExitCode);
        Assert.Contains("--incremental", repeated.Error);
        var unsupported = Compile("--incremental", "--target", "freestanding", "main.arcticc");
        Assert.Equal(2, unsupported.ExitCode);
        Assert.Contains("only supported for the native target", unsupported.Error);
    }

    [Fact]
    public void IncrementalCacheChecksInputAndObjectIntegrityAndReplacesDamagedRecords()
    {
        using var scratch = new ScratchDirectory();
        var cache = new NativeObjectCache(scratch.Path);
        string slot = NativeObjectCache.Hash("file:module", "release");
        string obj = scratch.Write("unit.o", "object 1");
        byte[] key = [1, 2, 3];
        Assert.Null(cache.Read(slot, key));
        cache.Store(slot, key, obj);
        Assert.Equal(File.ReadAllBytes(obj), cache.Read(slot, key));
        Assert.Null(cache.Read(slot, [1, 2, 4]));

        string record = Assert.Single(Directory.GetFiles(scratch.Path, "*.cache"));
        byte[] data = File.ReadAllBytes(record);
        data[^1] ^= 1;
        File.WriteAllBytes(record, data);
        Assert.Null(cache.Read(slot, key));
        File.WriteAllBytes(record, [0]);
        Assert.Null(cache.Read(slot, key));

        scratch.Write("unit.o", "object 2");
        cache.Store(slot, key, obj);
        Assert.Equal(File.ReadAllBytes(obj), cache.Read(slot, key));
        Assert.Equal(2, Directory.GetFiles(scratch.Path).Length);
    }

    [Fact]
    public void IncrementalObjectsKeepStableNamesAndIncludeModuleLayoutInImporter()
    {
        using var scratch = new ScratchDirectory();
        string entry = Path.Combine(scratch.Path, "main.arcticc");
        string first = scratch.Write("first.arcticc", "export func value() { return 1; }");
        string second = scratch.Write("second.arcticc", "export func value() { return 2; }");
        Dictionary<string, string> Emit(string code)
        {
            var statements = Parser.Parse(Lexer.Tokenize(code, entry));
            return CEmitter.EmitUnits(ModuleLoader.Expand(statements, entry), entry, debug: false)
                .ToDictionary(unit => unit.Name, unit => unit.Code);
        }

        const string a = """import "first.arcticc" as a;""";
        const string b = """import "second.arcticc" as b;""";
        var before = Emit(a + b);
        var reordered = Emit(b + a);
        Assert.Equal(before["file:" + first], reordered["file:" + first]);
        Assert.Equal(before["file:" + second], reordered["file:" + second]);
        Assert.NotEqual(before["entry"], reordered["entry"]);

        scratch.Write("first.arcticc", "export func value() { return 3; }");
        var implementation = Emit(a + b);
        Assert.NotEqual(before["file:" + first], implementation["file:" + first]);
        Assert.Equal(before["entry"], implementation["entry"]);

        scratch.Write("first.arcticc", "state = 1; export func value() { return state; }");
        var layout = Emit(a + b);
        Assert.NotEqual(before["entry"], layout["entry"]);
        Assert.Equal(before["file:" + second], layout["file:" + second]);
    }

    [WithTestGcc]
    public async Task IncrementalBuildRecompilesOnlyChangedUnitsAndSharesTransitiveState()
    {
        using var scratch = new ScratchDirectory();
        string gcc = Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!;
        string shared = scratch.Write("shared.arcticc", "n = 0; export func add() { n = n + 1; return n; }");
        scratch.Write("inline.arcticc", "func scale(x) { return x * 2; }");
        string left = scratch.Write("left.arcticc", """
            import "shared.arcticc" as counter;
            import "inline.arcticc";
            export func value() { return scale(counter.add()); }
            """);
        scratch.Write("right.arcticc", """
            import "./shared.arcticc" as other;
            export func value() { return other.add(); }
            """);
        string entry = scratch.Write("main.arcticc", """
            import "left.arcticc" as left;
            import "right.arcticc" as right;
            print(left.value()); print(":"); print(right.value());
            """);

        async Task<string> Build(string name, string expected, params string[] flags)
        {
            string target = Path.Combine(scratch.Path, name + ".exe");
            var result = Compile([entry, "--gcc", gcc, "--incremental", "-o", target, .. flags]);
            Assert.Empty(result.Error);
            Assert.Equal(0, result.ExitCode);
            var execution = await RunNative(target, scratch.Path);
            Assert.Empty(execution.Error);
            Assert.Equal(0, execution.ExitCode);
            Assert.Equal(expected, execution.Output);
            return result.Output;
        }

        string cold = await Build("cold", "2:2");
        Assert.Contains("Compiled object: file:" + shared, cold);
        Assert.Contains("linked 5.", cold);
        Assert.Contains("compiled 0, reused 5, linked 5.", await Build("warm", "2:2"));

        DateTime original = File.GetLastWriteTimeUtc(shared);
        scratch.Write("shared.arcticc", "n = 0; export func add() { n = n + 2; return n; }");
        File.SetLastWriteTimeUtc(shared, original);
        string leaf = await Build("leaf", "4:4");
        Assert.Contains("compiled 1, reused 4, linked 5.", leaf);
        Assert.Contains("Compiled object: file:" + shared, leaf);

        scratch.Write("inline.arcticc", "func scale(x) { return x * 3; }");
        string inline = await Build("inline", "6:4");
        Assert.Contains("compiled 1, reused 4, linked 5.", inline);
        Assert.Contains("Compiled object: file:" + left, inline);
        Assert.Contains("Compiled object: entry", await Build("debug", "6:4", "--debug"));

        string existing = Path.Combine(scratch.Path, "warm.exe");
        Assert.NotEqual(0, Compile(entry, "--incremental", "--gcc", gcc, "-o", existing).ExitCode);
        Assert.Equal("2:2", (await RunNative(existing, scratch.Path)).Output);
        scratch.Write("shared.arcticc", "n = ;");
        string failed = Path.Combine(scratch.Path, "failed.exe");
        Assert.NotEqual(0, Compile(entry, "--incremental", "--gcc", gcc, "-o", failed).ExitCode);
        Assert.False(File.Exists(failed));
    }
}
