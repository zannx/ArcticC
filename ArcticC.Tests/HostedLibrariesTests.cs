namespace ArcticC.Tests;

public sealed class HostedLibrariesTests
{
    [Fact]
    public void StringLibraryTrimsSplitsAndReturnsNullForInvalidNumbers()
    {
        var result = Run(
            ["run", "-"],
            """
            import "std:string" as str;
            fields = str.split("::Ž::::", "::");
            izpisi(str.trim("\t č \r\n") + "|" + len(fields) + "|" + fields[1]);
            izpisi("|" + str.parseNumber("-.5") + "|" + (str.parseNumber("1,5") == null));
            izpisi("|" + (str.parseNumber("9999999999999999999999999999999999") == null));
            """);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Error);
        Assert.Equal("č|4|Ž|-0.5|true|true", result.Output);
    }

    [Fact]
    public void GameKeepsResultsAcrossInterpreterRunsAndPreservesAnInvalidFile()
    {
        var directory = Directory.CreateTempSubdirectory("arcticc-results-");
        string path = Path.Combine(directory.FullName, "Rezultati Živa.txt");
        string sample = Path.Combine(AppContext.BaseDirectory, "Examples", "tic-tac-toe.arcticc");
        string[] command = ["run", sample, "--", path];
        try
        {
            var first = Run(command, "1\n4\n2\n5\n3\n");
            Assert.Equal(0, first.ExitCode);
            Assert.Empty(first.Error);
            Assert.Contains("Doslej X=0 O=0 remi=0", first.Output);
            Assert.Equal("1,0,0\n", File.ReadAllText(path));

            var second = Run(command, "1\n2\n3\n5\n4\n6\n8\n7\n9\n");
            Assert.Equal(0, second.ExitCode);
            Assert.Empty(second.Error);
            Assert.Contains("Doslej X=1 O=0 remi=0", second.Output);
            Assert.Contains("Remi!", second.Output);
            Assert.Equal("1,0,1\n", File.ReadAllText(path));

            File.WriteAllText(path, "invalid score");
            var invalid = Run(command, "1\n4\n2\n5\n3\n");
            Assert.Equal(0, invalid.ExitCode);
            Assert.Contains("Neveljavna oblika rezultatov", invalid.Output);
            Assert.Equal("invalid score", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    private static (int ExitCode, string Output, string Error) Run(string[] arguments, string input)
    {
        using var stdin = new StringReader(input);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = Program.Run(arguments, stdin, stdout, stderr);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
