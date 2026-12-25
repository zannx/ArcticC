using System.Text.Json.Nodes;

namespace ArcticC.Tests;

public sealed partial class PackageCommandTests
{
    private Dictionary<string, string> AppFiles() =>
        Directory.EnumerateFiles(At("app"), "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(At("app"), file), File.ReadAllText);

    [Fact]
    public void UpgradeRespectsNumericOrderingAndNeverSilentlySwitchesBreakingVersions()
    {
        foreach (string version in new[] { "1.2.1", "1.2.11", "1.2.3", "1.10.0", "1.9.9", "2.0.0" })
            Publish("value", version, $"export func tag() {{ return \"{version}\"; }}");
        foreach (string version in new[] { "0.3.1", "0.3.4", "0.4.0", "1.0.0" })
            Publish("beta", version, "export func value() { return 9; }");
        Write("app/arcticc.json", """{"custom": {"keep": true}}""");
        Ok("app", "add", "value@1.2.1");
        Ok("app", "add", "beta@0.3.1");
        var before = AppFiles();
        var rows = JsonNode.Parse(Ok("app", "outdated", "--json"))!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.Equal("beta", rows[0]!["name"]!.ToString());
        Assert.Equal("0.3.4", rows[0]!["recommended"]!.ToString());
        Assert.Equal("0.4.0", rows[0]!["minor"]!.ToString());
        Assert.Equal("1.2.11", rows[1]!["patch"]!.ToString());
        Assert.Equal("1.10.0", rows[1]!["recommended"]!.ToString());
        Assert.Equal("2.0.0", rows[1]!["latest"]!.ToString());
        Assert.DoesNotContain("beta@", Ok("app", "outdated", "value"));
        string preview = Ok("app", "upgrade", "--dry-run");
        Assert.Contains("beta@0.3.1 -> beta@0.3.4", preview);
        Assert.Contains("value@1.2.1 -> value@1.10.0", preview);
        Assert.Contains(rows[1]!["recommendedSha256"]!.ToString(), preview);
        Assert.Equal(before, AppFiles());
        Assert.False(Directory.Exists(At("app/.arcticc/packages/value/1.10.0")));
        Ok("app", "upgrade", "value", "--patch");
        Assert.Contains("value@1.2.11", Ok("app", "list"));
        Assert.Contains("beta@0.3.1", Ok("app", "list"));
        Ok("app", "upgrade");
        Assert.Contains("value@1.10.0", Ok("app", "list"));
        Assert.Contains("beta@0.3.4", Ok("app", "list"));
        Assert.Contains("No upgrades", Ok("app", "upgrade"));
        Ok("app", "upgrade", "beta", "--minor");
        Assert.Contains("beta@0.4.0", Ok("app", "list"));
        Ok("app", "upgrade", "--latest");
        Assert.Contains("value@2.0.0", Ok("app", "list"));
        Assert.Contains("beta@1.0.0", Ok("app", "list"));
        Assert.Contains("up to date", Ok("app", "outdated"));
        Ok("app", "restore", "--locked");
        Assert.True(JsonNode.Parse(File.ReadAllText(At("app/arcticc.json")))!["custom"]!["keep"]!.GetValue<bool>());
        string main = Write("app/main.arcticc", """import "dep:value" as v; print(v.tag());""");
        Assert.Equal("2.0.0", Run("run", main));
    }

    [Fact]
    public void UpgradeTracksChangesToTransitivePinsAndChecksExactDigest()
    {
        foreach (string version in new[] { "1.0.0", "1.1.0" })
        {
            Publish("base-lib", version, "export func value() { return 10; }");
            string project = "bridge-" + version;
            Ok(project, "init", "bridge", "--version", version);
            Ok(project, "install", "base-lib@" + version);
            Ok(project, "publish");
        }
        Ok("app", "install", "bridge@1.0.0");
        var before = AppFiles();
        Assert.Contains("not a direct", Fails("app", "upgrade", "base-lib"));
        Assert.Contains("SHA-256", Fails("app", "upgrade", "bridge@1.1.0", "--sha256", new string('0', 64)));
        var hits = JsonNode.Parse(Ok("app", "search", "bridge@", "--json"))!.AsArray();
        Assert.Equal("1.1.0", hits[0]!["version"]!.ToString());
        string digest = hits[0]!["sha256"]!.ToString();
        string preview = Ok("app", "upgrade", "bridge@1.1.0", "--sha256", digest, "--dry-run");
        Assert.Contains("+ base-lib@1.1.0 (transitive)", preview);
        Assert.Contains("- base-lib@1.0.0", preview);
        Assert.Equal(before, AppFiles());
        Ok("app", "upgrade", "bridge@1.1.0", "--sha256", digest);
        Assert.Contains("base-lib@1.1.0 (transitive)", Ok("app", "list"));
        Assert.DoesNotContain("base-lib@1.0.0", Ok("app", "list"));
        Assert.Contains("downgrade", Fails("app", "upgrade", "bridge@1.0.0"));
        Assert.Contains("SHA-256", Fails("app", "upgrade", "bridge@1.1.0", "--sha256", new string('0', 64)));
    }

    [Theory]
    [InlineData("registry/value/1.0.0.json")]
    [InlineData("registry/value/1.1.0.json")]
    [InlineData("app/.arcticc/packages/value/1.0.0/lib.arcticc")]
    public void UpgradeNeverReplacesTamperedContent(string path)
    {
        Publish("value", "1.0.0", "export func value() { return 10; }");
        Publish("value", "1.1.0", "export func value() { return 20; }");
        Ok("app", "install", "value@1.0.0");
        File.AppendAllText(At(path), " ");
        var before = AppFiles();
        Fails("app", "upgrade", "--dry-run");
        Fails("app", "upgrade");
        Assert.Equal(before, AppFiles());
    }

    [Fact]
    public void UpgradeValidatesEveryCandidateBeforeWriting()
    {
        foreach (string name in new[] { "alpha", "zulu" })
        {
            Publish(name, "1.0.0", "export func value() { return 10; }");
            Ok("app", "install", name);
        }
        Publish("alpha", "1.1.0", "export func value() { return 12; }");
        Write("zulu/arcticc.json", """{"packages":{"missing":"1.0.0"}}""");
        Ok("zulu", "init", "zulu", "--version", "1.1.0");
        Ok("zulu", "publish");
        var before = AppFiles();
        Fails("app", "upgrade");
        Assert.Equal(before, AppFiles());
        File.Delete(At("app/arcticc.lock.json"));
        Assert.Contains("Missing arcticc.lock.json", Fails("app", "upgrade", "alpha"));
        Assert.False(File.Exists(At("app/arcticc.lock.json")));
    }

    [Theory]
    [InlineData("upgrade", "--patch", "--minor")]
    [InlineData("upgrade", "value@1.0.0", "--latest")]
    [InlineData("upgrade", "--sha256", "abc")]
    [InlineData("upgrade", "--locked")]
    [InlineData("outdated", "--dry-run")]
    [InlineData("upgrade", "--json")]
    public void RejectsConflictingUpgradeOptions(params string[] args)
    {
        Assert.Contains("Usage:", Fails("app", args));
        Assert.False(Directory.Exists(At("app")));
    }
}
