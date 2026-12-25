using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Tests;

// Keep these inputs and expected results independent of the current templates.
// The same fixtures run against 0.5.0-beta.2 and 1.0 using the native test harness.
public sealed partial class NativeCompilerTests
{
    private const string BetaManifest = """{"dependencies":{"counter":"counter.arcticc"}}""";
    private const string BetaLibrary = """
        count = 0;
        export func next(step = 1) {
            count = count + step;
            return count;
        }
        """;

    private static readonly (string Name, string Program, string Output)[] BetaPrograms =
    [
        ("dynamic", """
            ° Type names are ordinary variable names in old programs. °
            number = 3;
            string = "4";
            bool = true;
            func outer(value) {
                func add(n) { value = value + n; }
                add(2);
                { local value = false; assert(not value); }
                return value;
            }
            type Point { x; y; }
            local point = Point(y: string * 2, x: outer(number));
            local alias = point;
            alias.x = alias.x + 1;
            print(point.x, point.y, bool, number == "3");
            number = "changed";
            number = [number, null];
            print("|", number[0], number[1] == null);
            """, "6,8,true,false|,changed,true"),
        ("modules", """
            import "dep:counter" as first;
            import "./counter.arcticc" as second;
            import "std:math" as math;
            func pair(left, right = 0) { return left * 10 + right; }
            local value = pair(right: first.next(), left: second.next());
            print(value, pair(3), first.next(step: 5), math.clamp(11, 0, 10));
            """, "21,30,7,10"),
        ("slovenian", """
            #jezik sl
            uvozi "std:json" kot json;
            naštevanje Izbira { Vsota, Dvojno }
            func izračun(podatki, način = Izbira.Vsota) {
                lokalno vsota = 0;
                za (n : podatki) {
                    izberi (način) {
                        primer Izbira.Vsota: vsota = vsota + n;
                        primer Izbira.Dvojno: vsota = vsota + 2 * n;
                    }
                }
                vrni vsota;
            }
            lokalno rezultat = json.tryParse(text: "[2,4,7]");
            če (rezultat.ok) {
                izpisi($"Vsota {izračun(rezultat.value)}, dvojno {izračun(rezultat.value, način: Izbira.Dvojno)}");
            } sicer { izpisi("napaka"); }
            """, "Vsota 13, dvojno 26"),
        ("collections", """
            local names = list();
            local scores = dict();
            push(names, "Ana");
            push(names, "Jan");
            scores["Ana"] = 2;
            scores["Jan"] = 3;
            local sum = 0;
            for (local i = 0; i < len(names); i = i + 1) {
                sum = sum + scores[names[i]];
            }
            print(sum, remove(scores, pop(names)), len(names), scores["Jan"] == null);
            """, "5,true,1,true")
    ];

    [Fact]
    public void CompatibilityBetaProgramsRunUnmodifiedInTheInterpreter()
    {
        using var scratch = new ScratchDirectory();
        string manifest = scratch.Write("arcticc.json", BetaManifest);
        string library = scratch.Write("counter.arcticc", BetaLibrary);
        foreach (var (name, source, expected) in BetaPrograms)
        {
            string entry = scratch.Write(name + ".arcticc", source);
            using var output = new StringWriter();
            using var error = new StringWriter();
            int code = Program.Run(["run", entry], TextReader.Null, output, error);
            Assert.True(code == 0, $"{name}: {error}");
            Assert.Equal(expected, output.ToString());
            Assert.Equal(source, File.ReadAllText(entry));
        }
        Assert.Equal(BetaManifest, File.ReadAllText(manifest));
        Assert.Equal(BetaLibrary, File.ReadAllText(library));
    }

    [WithTestGcc]
    public async Task CompatibilityBetaProgramsRunUnmodifiedAsNativeExecutables()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("arcticc.json", BetaManifest);
        scratch.Write("counter.arcticc", BetaLibrary);
        foreach (var (name, source, expected) in BetaPrograms)
        {
            string entry = scratch.Write(name + ".arcticc", source);
            string binary = Path.Combine(scratch.Path, OperatingSystem.IsWindows() ? name + ".exe" : name);
            var build = Compile(entry, "--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!, "-o", binary);
            Assert.True(build.ExitCode == 0, $"{name}: {build.Error}");
            var result = await RunNative(binary, scratch.Path);
            Assert.True(result.ExitCode == 0, $"{name}: {result.Error}");
            Assert.Equal(expected, result.Output);
            Assert.Equal(source, File.ReadAllText(entry));
        }
    }

    [Fact]
    public void CompatibilityBetaHostedPreviewResolvesFlatLayoutAndHandlerDependency()
    {
        using var scratch = new ScratchDirectory();
        scratch.Write("arcticc.json", BetaManifest);
        scratch.Write("counter.arcticc", BetaLibrary);
        const string source = """
            import "dep:counter" as data;
            func Greet(input) { return "Hello " + input + " #" + data.next(); }
            """;
        string entry = scratch.Write("main.arcticc", source);
        string layout = scratch.Write("layout.arcticui", """
            <Window Title="Greeting">
                <StackPanel>
                    <TextBox Name="input" />
                    <Button Text="Greet" Click="Greet" />
                    <TextBlock Text="{result}" />
                </StackPanel>
            </Window>
            """);
        ProjectWorkspace project = ProjectWorkspace.Open(scratch.Path);
        Assert.False(project.IsFreestanding);
        Assert.Equal(layout, project.StartupSourcePath);
        Assert.Equal(entry, ProjectWorkspace.SourceFilePath(project.RootPath));
        VisualMarkup markup = VisualMarkup.Load(layout);
        string name = Assert.Single(markup.Handlers);
        var program = Parser.Parse(Lexer.Tokenize(source, entry));
        var handler = Assert.Single(program.OfType<FunctionStatement>(), f => f.Name == name);
        string? text = Interpreter.InvokeVisualHandler(program, entry, handler, "Ana", default);
        Assert.Equal("Hello Ana #1", text);
        Assert.Contains("Hello Ana #1", markup.Render(message: text, input: "Ana"));
    }

    [Fact]
    public void CompatibilityBetaFreestandingCounterStillAcceptsTwoPreviewEvents()
    {
        ProjectWorkspace project = ProjectWorkspace.Open(BetaCounterPath);
        Assert.True(project.IsFreestanding);
        string entry = ProjectWorkspace.SourceFilePath(project.RootPath);
        string source = File.ReadAllText(entry);
        Assert.Null(SourceCheck.FindError(source, entry, strict: true));
        VisualMarkup markup = VisualMarkup.Load(project.StartupSourcePath!);
        string name = Assert.Single(markup.Handlers);
        var program = Parser.Parse(Lexer.Tokenize(source, entry));
        var handler = Assert.Single(program.OfType<FunctionStatement>(), f => f.Name == name);
        var preview = new Interpreter.VisualSession(program, entry, default);
        int count = preview.InvokeCounter(handler, 0, default);
        Assert.Equal(1, count);
        count = preview.InvokeCounter(handler, count, default);
        Assert.Equal(2, count);
        Assert.Contains("Stevec: 2", markup.Render(freestanding: true, counter: count));
    }

    [WithTestGcc]
    public void CompatibilityBetaFreestandingCounterBuildsAsMultiboot()
    {
        using var scratch = new ScratchDirectory();
        string image = FreestandingProjectImage.Build(BetaCounterPath, Path.Combine(scratch.Path, "counter.bin"),
            Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC"));
        var result = BootImageInspector.Inspect(image);
        Assert.Equal(BootImageFormat.Multiboot, result.Format);
        Assert.NotEmpty(result.LoadSegments);
    }

    private static string BetaCounterPath => Path.Combine(AppContext.BaseDirectory, "Examples", "freestanding-visual-counter");
}
