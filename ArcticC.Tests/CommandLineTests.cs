namespace ArcticC.Tests;

public sealed class CommandLineTests
{
    [Fact]
    public void RunsFileWithOnlyProgramOutput()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "hello.arcticc");
        var result = Run(["run", path]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("Hello, world!\n", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void KeepsTraceOffProgramOutput()
    {
        var result = Run(["run", "--trace", "-"], "izpisi(\"hello\");");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("hello", result.Output);
        Assert.Contains("tokens", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ast", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AstIncludesNestedStatements()
    {
        var result = Run(["ast", "-"], "func f() { if (true) { izpisi(\"nested\"); } }");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("nested", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void TokensIncludeSourcePosition()
    {
        var result = Run(["tokens", "-"], "\n   value = 2;");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("2:4", result.Output);
        Assert.Contains("value", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void ShowsSyntaxDiagnosticWithPositionAndFailureStatus()
    {
        var result = Run(["run", "-"], "x = 1;\nizpisi(\"oops);");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("<stdin>:2:8:", result.Error);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("run")]
    public void RejectsInvalidCommandLine(string command)
    {
        var result = Run([command]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("--help", result.Error);
    }

    [Fact]
    public void ReportsMissingFile()
    {
        var result = Run(["run", Path.Combine(AppContext.BaseDirectory, "missing.arcticc")]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("missing.arcticc", result.Error);
    }

    [Fact]
    public void ExitsReplOnEofAndCanRunTheBufferAgain()
    {
        var result = Run([], "x = 1;\nizpisi(x);\nrun\nrun\n");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("11", result.Output);
        Assert.Empty(result.Error);
    }

    private static (int ExitCode, string Output, string Error) Run(string[] args, string source = "")
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(args, input, output, error, false);
        return (exitCode, output.ToString(), error.ToString());
    }
}
