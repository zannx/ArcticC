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
    public void RunFileUsesTheInjectedReaderForProgramInput()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-input-tests-");
        try
        {
            string path = Path.Combine(directory.FullName, "read.arcticc");
            File.WriteAllText(path, "value = preberi(); izpisi(\"read: \" + value);");

            var result = Run(["run", path], "injected value\r\n");

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("read: injected value", result.Output);
            Assert.Empty(result.Error);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void RunFromStdinLeavesPreberiAtEofAfterConsumingTheSource()
    {
        var result = Run(["run", "-"], "izpisi(preberi() == null);");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("true", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void RunPassesArgumentsAfterTheSeparatorLiterally()
    {
        var result = Run(
            ["run", "-", "--", "--help", "--trace", "", "Živa pot"],
            """
            first = args();
            first[0] = "changed";
            actual = args();
            izpisi(len(actual) + "|" + actual[0] + "|" + actual[1] + "|" + actual[2] + "|" + actual[3]);
            """);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("4|--help|--trace||Živa pot", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void RunsControlFlowExample()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "control-flow.arcticc");
        var result = Run(["run", path]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            "for: 0 1 3 4 5 6\ngrade: B\nswitch: two\nlogic: ready, exclusive, clear\noptional: null\n",
            result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void DonutExampleRendersTwentyChangingFrames()
    {
        const string clear = "\u001b[2J";
        const string home = "\u001b[H";
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "donut.arcticc");
        var result = Run(["run", path]);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Error);
        Assert.StartsWith(clear + home, result.Output, StringComparison.Ordinal);
        Assert.EndsWith("\r\n", result.Output, StringComparison.Ordinal);
        string[] frames = result.Output[(clear.Length + home.Length)..].Split(home);
        Assert.Equal(20, frames.Length);
        Assert.True(frames.Distinct(StringComparer.Ordinal).Count() >= 10);

        foreach (string frame in frames)
        {
            string[] rows = frame.TrimEnd('\r', '\n').Split("\r\n");
            Assert.Equal(25, rows.Length);
            Assert.All(rows, row => Assert.Equal(56, row.Length));
            Assert.DoesNotContain("\u001b", frame, StringComparison.Ordinal);
            Assert.True(frame.Where(c => c is not (' ' or '\r' or '\n')).Distinct().Count() >= 3);
        }

        string firstCenterRow = frames[0].Split("\r\n")[12];
        Assert.Equal("  ", firstCenterRow[27..29]);
        Assert.Contains(firstCenterRow[..27], c => c != ' ');
        Assert.Contains(firstCenterRow[29..], c => c != ' ');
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
    public void ApiListsExplicitExportsInOrderWithoutLoadingOrRunningSource()
    {
        var result = Run(["api", "-"], """
            import "missing.arcticc" as missing;
            izpisi("wrong");
            func helper() { return 1; }
            export type Empty {}
            export func sestej(a, b) { return a + b; }
            type Hidden { value; }
            export type Point { x; y; }
            """);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            "export type Empty {}\nexport func sestej(a, b)\nexport type Point { x; y; }\n",
            result.Output.ReplaceLineEndings("\n"));
        Assert.Empty(result.Error);
    }

    [Fact]
    public void ApiListsLegacyTopLevelCallablesFromAFile()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-api-tests-");
        try
        {
            string path = Path.Combine(directory.FullName, "legacy.arcticc");
            File.WriteAllText(path, """
                func outer() { func inner() {} }
                type Pair { first; second; }
                value = 42;
                """);

            var result = Run(["api", path]);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("func outer()\ntype Pair { first; second; }\n", result.Output.ReplaceLineEndings("\n"));
            Assert.Empty(result.Error);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ApiReportsSourceErrorsWithoutPartialOutput()
    {
        var result = Run(["api", "-"], "export func good() {}\nexport type Broken { value }");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("<stdin>:2:", result.Error, StringComparison.Ordinal);
        Assert.Contains("Expected ';'", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckFromStdinValidatesSyntaxAndImportsWithoutRunningCode()
    {
        var result = Run(["check", "-"], """
            import "std:math" as math;
            izpisi("wrong");
            assert(false);
            """);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("Syntax and imports OK.\n", result.Output.ReplaceLineEndings("\n"));
        Assert.Empty(result.Error);
    }

    [Fact]
    public void CheckReportsSyntaxErrorsAtTheSourcePosition()
    {
        var result = Run(["check", "-"], "x = 1;\nizpisi(\"oops);");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("<stdin>:2:8: error:", result.Error, StringComparison.Ordinal);
        Assert.Contains("Unterminated string literal", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void AstDisplaysWhileAndEscapesTerminalControls()
    {
        var result = Run(["ast", "-"], """while (false) { izpisi("\e[H"); }""");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("While", result.Output);
        Assert.Contains(@"\e[H", result.Output);
        Assert.DoesNotContain("\u001b", result.Output, StringComparison.Ordinal);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void AstDisplaysForAndNestedSwitchArms()
    {
        var result = Run(["ast", "-"], "for (;;) { switch (true) { case true: break; default: continue; } }");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("For", result.Output);
        Assert.Contains("Switch", result.Output);
        Assert.Contains("Case", result.Output);
        Assert.Contains("Break", result.Output);
        Assert.Contains("Default", result.Output);
        Assert.Contains("Continue", result.Output);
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
    [InlineData("api")]
    [InlineData("check")]
    public void RejectsInvalidCommandLine(string command)
    {
        var result = Run([command]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("--help", result.Error);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("check")]
    public void ReportsMissingFile(string command)
    {
        var result = Run([command, Path.Combine(AppContext.BaseDirectory, "missing.arcticc")]);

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
