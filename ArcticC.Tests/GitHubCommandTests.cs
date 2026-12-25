using ArcticC.Tooling;
using System.Text;

namespace ArcticC.Tests;

public sealed class GitHubCommandTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-publish-");
    private string Source => Path.Combine(_root.FullName, "moj primer.arcticc");
    private const string Code = "izpiši(\"Živjo\");";
    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData("bad/repo --starter game")]
    [InlineData("a --starter typo")]
    [InlineData("a --starter game --playground")]
    [InlineData("a --playground --file main.arcticc")]
    [InlineData("a --file private.key")]
    [InlineData("a --file main.arcticc --template")]
    [InlineData("a --playground --template")]
    [InlineData("a --public --public --playground")]
    [InlineData("a --public")]
    [InlineData("a --starter")]
    [InlineData("a --starter desktop --yes")]
    [InlineData("-x --starter desktop")]
    public void RejectsInvalidInputBeforeLogin(string command)
    {
        using var errors = new StringWriter();
        Assert.Equal(2, GitHubCommand.Run(command.Split(' '), TextReader.Null, TextWriter.Null,
            errors, () => throw new Exception(), (_, _, _, _, _) => throw new Exception()));
        Assert.Contains("Usage:", errors.ToString());
    }

    [Theory]
    [InlineData("game")]
    [InlineData("desktop")]
    [InlineData("microcontroller")]
    public void LocalAndPublishedStartersAreIdentical(string starter)
    {
        string path = Path.Combine(_root.FullName, "folder");
        Assert.Equal(0, NewCommand.Run([starter, path, "--github"], TextWriter.Null, TextWriter.Null));
        bool published = false;
        int result = GitHubCommand.Run(["Ice", "--starter", starter, "--public", "--template"],
            new StringReader("me/Ice\n"), TextWriter.Null, TextWriter.Null, () => "me",
            (owner, name, isPublic, asTemplate, files) =>
            {
                Assert.Equal(("me", "Ice", true, true), (owner, name, isPublic, asTemplate));
                Assert.Equal(Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length, files.Count);
                Assert.Contains(".github/workflows/arcticc.yml", files.Keys);
                foreach (var (relative, bytes) in files)
                    Assert.Equal(File.ReadAllBytes(Path.Combine(path, relative)), bytes);
                published = true;
                return "https://github.com/me/Ice";
            });
        Assert.Equal(0, result);
        Assert.True(published);
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("other/ice")]
    [InlineData("me/Ice")]
    public void RequiresExactConfirmation(string answer)
    {
        File.WriteAllText(Source, Code);
        using var output = new StringWriter();
        Assert.Equal(1, GitHubCommand.Run(["ice", "--file", Source], new StringReader(answer),
            output, TextWriter.Null, () => "me", (_, _, _, _, _) => throw new Exception()));
        Assert.Contains("Cancelled", output.ToString());
        Assert.Contains(Code, output.ToString());
    }

    [Fact]
    public void FileUploadIsPrivateAndIsolated()
    {
        File.WriteAllText(Source, Code);
        File.WriteAllText(Path.Combine(_root.FullName, "private.txt"), "unrelated-private-sentinel");
        using var output = new StringWriter();
        Assert.Equal(0, GitHubCommand.Run(["ice", "--file", Source], new StringReader("me/ice"),
            output, TextWriter.Null, () => "me", (owner, name, isPublic, asTemplate, files) =>
            {
                Assert.Equal(("me", "ice", false, false), (owner, name, isPublic, asTemplate));
                Assert.Single(files);
                Assert.Equal(Code, Encoding.UTF8.GetString(files["main.arcticc"]));
                return "https://github.com/me/ice";
            }));
        Assert.DoesNotContain("unrelated-private-sentinel", output.ToString());
        Assert.Contains("https://github.com/me/ice", output.ToString());
    }

    [Fact]
    public void DryRunEscapesControlsAndNeverContactsGitHub()
    {
        File.WriteAllText(Source, Code + "\u001b[2J\u202e");
        using var output = new StringWriter();
        Assert.Equal(0, GitHubCommand.Run(["ice", "--file", Source, "--dry-run"], TextReader.Null,
            output, TextWriter.Null, () => throw new Exception(), (_, _, _, _, _) => throw new Exception()));
        Assert.Contains(Code, output.ToString());
        Assert.DoesNotContain('\u001b', output.ToString());
        Assert.Contains(@"\u{1B}[2J\u{202E}", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain('\u202e', output.ToString());
        Assert.Contains("Nothing sent", output.ToString());
    }

    [Fact]
    public void InvalidSourcesAreRejected()
    {
        foreach (byte[] bytes in new byte[][] { [], [0xff], [0, 1], [32, 10], Encoding.UTF8.GetBytes(new string('a', 32769)) })
        {
            File.WriteAllBytes(Source, bytes);
            Assert.Equal(2, Program.Run(["github", "ice", "--file", Source, "--dry-run"],
                TextReader.Null, TextWriter.Null, TextWriter.Null));
        }
    }
}
