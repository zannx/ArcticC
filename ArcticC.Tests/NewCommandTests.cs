using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class NewCommandTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-new-");

    private string Project => Path.Combine(_root.FullName, "Prvi projekt Ž");
    private string Source => Path.Combine(Project, "main.arcticc");

    public void Dispose() => _root.Delete(recursive: true);

    private static string Run(string[] args, string input = "", int expected = 0)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int status = Program.Run(args, new StringReader(input), output, error);
        Assert.True(status == expected, $"Unexpected status {status}. {output} {error}");
        if (expected != 0)
            Assert.NotEmpty(error.ToString());
        return output.ToString();
    }

    [Theory]
    [InlineData("--list")]
    [InlineData("--help")]
    [InlineData("-h")]
    public void ListsAvailableStarters(string option)
    {
        string usage = Run(["new", option]);
        foreach (string starter in new[] { "game", "desktop", "microcontroller", "modular" })
            Assert.Contains(starter, usage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("game")]
    [InlineData("modular")]
    [InlineData("desktop")]
    [InlineData("microcontroller")]
    public void GeneratesSelfContainedProjectsWithRunnableTests(string starter)
    {
        string result = Run(["new", starter, Project + Path.DirectorySeparatorChar]);
        Assert.Contains(starter == "desktop" ? "arcticc serve ." : "arcticc run main.arcticc", result);
        Assert.Contains("MIT License", File.ReadAllText(Path.Combine(Project, "LICENSE")));
        Assert.Contains("arcticc test", File.ReadAllText(Path.Combine(Project, "README.md")));
        ProjectWorkspace workspace = ProjectWorkspace.Open(Project);
        Assert.Equal(starter == "desktop" ? Path.Combine(Project, "layout.arcticui") : Source, workspace.StartupSourcePath);
        Run(["fmt", "--check", Project]);
        Run(["check", "--strict", Source]);
        Assert.Contains("1 passed", Run(["test", Project]));
        Assert.Single(_root.GetFileSystemInfos());
    }

    [Fact]
    public void GameAllowsResetAndStopsAtTheBeaconOrEndOfInput()
    {
        Run(["new", "game", Project]);
        string transcript = Run(["run", Source], "w\ns\nr\ns\nd\nw\na\ns\n");
        Assert.Contains("No move", transcript);
        Assert.Contains("Beacon reached in 5 moves!", transcript);
        Assert.DoesNotContain("Beacon reached", Run(["run", Source]));
    }

    [Fact]
    public void DesktopButtonsCallTemperatureHandlers()
    {
        Run(["new", "desktop", Project]);
        var layout = VisualMarkup.Load(Path.Combine(Project, "layout.arcticui"));
        var program = Parser.Parse(Lexer.Tokenize(File.ReadAllText(Source), Source));
        Assert.Equal(2, layout.Handlers.Count);
        foreach (string name in layout.Handlers)
        {
            var handler = Assert.Single(program.OfType<FunctionStatement>(), node => node.Name == name);
            string? answer = Interpreter.InvokeVisualHandler(program, Source, handler, "32", CancellationToken.None);
            Assert.Equal(name == "FromCelsius" ? "89.6 °F" : "0 °C", answer);
        }
    }

    [Fact]
    public void LedSimulationAndSketchShareTheSamePattern()
    {
        Run(["new", "microcontroller", Project]);
        Assert.Equal("0 ms  HIGH\n150 ms  LOW\n250 ms  HIGH\n400 ms  LOW\n1000 ms  repeat\n",
            Run(["run", Source]));
        string sketch = Run(["run", Source, "--", "sketch"]);
        Assert.StartsWith("void setup()", sketch);
        Assert.Contains("digitalWrite(LED_BUILTIN, LOW);\n  delay(600UL);", sketch);
        File.WriteAllText(Source, File.ReadAllText(Source).Replace("[150, 100, 150, 600]", "[50, 25]"));
        Assert.Equal("0 ms  HIGH\n50 ms  LOW\n75 ms  repeat\n", Run(["run", Source]));
        Assert.Contains("delay(25UL)", Run(["run", Source, "--", "sketch"]));
    }

    [Fact]
    public void RejectsUnknownTemplatesExtraArgumentsAndUnsafeDestinations()
    {
        Run(["new"], expected: 2);
        Run(["new", "unknown", Project], expected: 2);
        Run(["new", "game", Project, "--", "arg"], expected: 2);
        Run(["new", "desktop", Project, "--force"], expected: 2);
        Run(["new", "game", Path.Combine(Project, "nested")], expected: 2);
        Run(["new", "game", Path.Combine(_root.FullName, "CON")], expected: 2);
        Assert.Empty(_root.GetFileSystemInfos());

        File.WriteAllText(Project, "user content");
        Run(["new", "game", Project], expected: 2);
        Assert.Equal("user content", File.ReadAllText(Project));
        Assert.Single(_root.GetFileSystemInfos());
    }

    [Fact]
    public void NeverReplacesAnExistingProject()
    {
        Run(["new", "game", Project]);
        File.WriteAllText(Source, "local edits");
        Run(["new", "desktop", Project], expected: 2);
        Assert.Equal("local edits", File.ReadAllText(Source));
        Assert.False(File.Exists(Path.Combine(Project, "layout.arcticui")));
        Assert.Single(_root.GetFileSystemInfos());
    }
}
