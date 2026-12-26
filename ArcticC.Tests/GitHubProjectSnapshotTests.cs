using ArcticC.Tooling;
using System.Text;
using System.Text.Json;

namespace ArcticC.Tests;

public sealed class GitHubProjectSnapshotTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-publish-");

    public GitHubProjectSnapshotTests()
    {
        Write("arcticc.json", "{}");
        Write("src/main.arcticc", "#jezik sl\nizpiši(\"Živjo\");");
    }

    private string Write(string path, string content)
    {
        string file = Path.Combine(root.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void OnlyProjectTextIsOfferedAndOnlyChosenBytesAreSent()
    {
        string[] others = ["src/logic.arcticc", "ui/layout.arcticui", "tests/check.test.arcticc",
            "README.md", "LICENSE", "arcticc.lock.json"];
        foreach (string path in others)
            Write(path, "example");
        foreach (string path in new[] { ".github/workflows/test.yml", ".git/config", ".env", ".hidden.arcticc",
            ".arcticc/packages/pkg/lib.arcticc", "storage.img", "private/notes.arcticc", "bin/debug.arcticc",
            "logs/README.md", "profiles.json", "other/.git/config", "other/main.arcticc", "keys.pfx" })
            Write(path, "skip");

        var snapshot = GitHubProjectSnapshot.Capture(root.FullName);
        Assert.Equal(others.Append("src/main.arcticc").Append("arcticc.json").Order(StringComparer.Ordinal), snapshot.Paths);
        Write("src/main.arcticc", "do not upload");
        var selected = snapshot.SelectFiles(["arcticc.json", "src/main.arcticc"]);
        Assert.Equal(2, selected.Count);
        Assert.Contains("Živjo", snapshot.Preview("src/main.arcticc"));
        Assert.Equal("#jezik sl\nizpiši(\"Živjo\");", Encoding.UTF8.GetString(selected["src/main.arcticc"]));
        selected["src/main.arcticc"][0] = 0;
        Assert.StartsWith("#jezik", snapshot.Preview("src/main.arcticc"));
    }

    [Fact]
    public void SelectionMustBeARealSubsetWithASourceAndManifest()
    {
        var snapshot = GitHubProjectSnapshot.Capture(root.FullName);
        Assert.Throws<InvalidDataException>(() => snapshot.SelectFiles(["src/main.arcticc"]));
        Assert.Throws<InvalidDataException>(() => snapshot.SelectFiles(["arcticc.json"]));
        Assert.Throws<InvalidDataException>(() => snapshot.SelectFiles(["arcticc.json", "../src/main.arcticc"]));
        Assert.Throws<InvalidDataException>(() => snapshot.SelectFiles(["arcticc.json", "src/main.arcticc", ".env"]));
        Assert.Throws<InvalidDataException>(() => snapshot.SelectFiles(["arcticc.json", "src/main.arcticc", "src/main.arcticc"]));
    }

    [Fact]
    public void BlockCommonSecretsAndShowDirectionControls()
    {
        Write("README.md", "github_pat_" + new string('A', 24));
        Write("bad.arcticc", "-----BEGIN RSA PRIVATE KEY-----");
        Write("src/main.arcticc", "print(\"test\u202e\");\r\nprint(2);");
        var snapshot = GitHubProjectSnapshot.Capture(root.FullName);
        Assert.Equal(["README.md", "bad.arcticc"], snapshot.Blocked.Order(StringComparer.Ordinal));
        Assert.Equal(["arcticc.json", "src/main.arcticc"], snapshot.Paths);
        Assert.Contains(@"\u{202E}", snapshot.Preview("src/main.arcticc"));
        Assert.DoesNotContain(@"\u{D}", snapshot.Preview("src/main.arcticc"));
        Write("arcticc.json", JsonSerializer.Serialize(new { key = "ghp_" + new string('B', 32) }));
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(root.FullName));
    }

    [Fact]
    public void CancelOrRejectUnreadableAndOversizedProjects()
    {
        Assert.Throws<OperationCanceledException>(() => GitHubProjectSnapshot.Capture(root.FullName, new(true)));
        var path = Write("src/main.arcticc", "text\0binary");
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(root.FullName));
        File.WriteAllBytes(path, [0xff]);
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(root.FullName));
        File.WriteAllText(path, new string('x', 512 * 1024 + 1));
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(root.FullName));
    }

    [Fact]
    public void UsesGitIgnoreBeforeReadingFilesWithoutTrustingRepositoryConfiguration()
    {
        // The real Git on PATH evaluates syntax and negation in both files.
        // The malformed config would make Git fail if the project controlled it.
        Write(".git/config", "invalid git config [\n");
        Write(".gitignore", "/rootonly.arcticc\n**/*.dev.arcticc\ncache/\n");
        Write("src/.gitignore", "!keep.dev.arcticc\ncache[1-3]?.arcticc\n");
        Write("src/keep.dev.arcticc", "allowed");
        Write("src/rootonly.arcticc", "allowed");
        Write("src/žaba.dev.arcticc", "dropped\0before reading");
        Write("src/cache1a.arcticc", "ignored");
        Write("cache/secret.arcticc", "ignored");
        Write("rootonly.arcticc", "ignored");
        var snapshot = GitHubProjectSnapshot.Capture(root.FullName);
        Assert.Equal(4, snapshot.IgnoredCount);
        Assert.Equal(["arcticc.json", "src/keep.dev.arcticc", "src/main.arcticc", "src/rootonly.arcticc"], snapshot.Paths);
        Assert.Throws<InvalidDataException>(() =>
            snapshot.SelectFiles(["arcticc.json", "src/main.arcticc", "rootonly.arcticc"]));
        Write(".gitignore", "arcticc.json\n**/*.dev.arcticc\n");
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(root.FullName));
    }

    [Fact]
    public void RulesCanMatchNothingAndProjectCannotSupplyGit()
    {
        Write(".gitignore", "unused/\n!main.arcticc\n");
        var gitPath = Write("tools/" + (OperatingSystem.IsWindows() ? "git.exe" : "git"), "fake");
        string unsafePath = string.Join(Path.PathSeparator, ".", root.FullName, Path.GetDirectoryName(gitPath));
        Assert.Throws<IOException>(() => GitHubIgnore.FindGit(root.FullName, unsafePath));
        Assert.Equal(0, GitHubProjectSnapshot.Capture(root.FullName).IgnoredCount);
    }

    [Fact]
    public void DoNotFollowLinks()
    {
        string linked = Path.Combine(root.FullName, "linked");
        try
        {
            Directory.CreateSymbolicLink(linked, Path.Combine(root.FullName, "src"));
            File.CreateSymbolicLink(Path.Combine(root.FullName, "external.arcticc"),
                Path.Combine(root.FullName, "src/main.arcticc"));
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
        catch (IOException) when (OperatingSystem.IsWindows()) { return; }

        var snapshot = GitHubProjectSnapshot.Capture(root.FullName);
        Assert.Equal(["arcticc.json", "src/main.arcticc"], snapshot.Paths);
        Assert.Throws<InvalidDataException>(() => GitHubProjectSnapshot.Capture(linked));
    }
}
