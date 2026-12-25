using ArcticC.Projects;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace ArcticC.Tests;

public sealed partial class PackageCommandTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("arcticc-packages-");

    private string At(string path) => Path.Combine(_root.FullName, path);

    private string Write(string relative, string text)
    {
        string path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private (int Code, string Output, string Error) Invoke(string project, string registry, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = Program.Run(["pkg", .. args, "--project", At(project), "--registry", registry],
            TextReader.Null, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private string Ok(string project, params string[] args)
    {
        var result = Invoke(project, At("registry"), args);
        Assert.True(result.Code == 0, result.Error);
        return result.Output;
    }

    private string Fails(string project, params string[] args)
    {
        var result = Invoke(project, At("registry"), args);
        Assert.Equal(2, result.Code);
        Assert.NotEmpty(result.Error);
        return result.Error;
    }

    private string Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = Program.Run(args, TextReader.Null, output, error);
        Assert.True(code == 0, error.ToString());
        return output.ToString();
    }

    private void Publish(string name, string version, string source)
    {
        string project = name + "-" + version;
        Write(project + "/src/lib.arcticc", source);
        Ok(project, "init", name, "--version", version);
        Ok(project, "publish");
    }

    [Fact]
    public void InstallUsesTheExistingRegistryAndRestoresWithoutRepinning()
    {
        Publish("value", "1.0.0", "export func number() { return 7; }");
        string[] options = ["--project", At("app"), "--registry", At("registry")];
        Assert.Contains("value@1.0.0", Run(["install", "value", .. options]));
        Publish("value", "2.0.0", "export func number() { return 8; }");
        string main = Write("app/main.arcticc", "import \"dep:value\" as v; print(v.number());");
        string entry = At("app/.arcticc/packages/value/1.0.0/lib.arcticc");
        string locked = File.ReadAllText(At("app/arcticc.lock.json"));
        File.Delete(entry);
        Assert.Contains("Restored 1", Run(["install", "--locked", .. options]));
        Assert.Equal("7", Run("run", main));
        Assert.Equal(locked, File.ReadAllText(At("app/arcticc.lock.json")));
        Assert.Contains("value@2.0.0", Run(["install", "value@2.0.0", .. options]));
        Assert.Equal("8", Run("run", main));
    }

    [Fact]
    public void BundledRegistryProvidesTransitiveSourcesOffline()
    {
        string[] options = ["--project", At("offline"), "--bundled"];
        Assert.Contains("arcticc install", Run("install", "--help"));
        Assert.Contains("telemetry@1.0.0", Run("pkg", "search", "--bundled"));
        Run(["install", "telemetry", .. options]);
        Assert.Contains("series@1.0.0 (transitive)", Ok("offline", "list"));
        Run(["install", "series", .. options]);
        Run(["install", .. options]);
        string main = Write("offline/main.arcticc", "import \"dep:series\" as s; print(s.summarize([6, 8]).mean);");
        Assert.Equal("7", Run("run", main));
    }

    [Theory]
    [InlineData("--bundled", "--registry", "ignored")]
    [InlineData("--registry", "ignored", "--bundled")]
    [InlineData("--locked", "series")]
    [InlineData("--bundled", "series@9.0.0")]
    [InlineData("--bundled", "series", "telemetry")]
    [InlineData("--bundled", "series", "--")]
    public void InvalidInstallDoesNotCreateAProject(params string[] args)
    {
        using var error = new StringWriter();
        Assert.Equal(2, Program.Run(["install", "--project", At("app"), .. args],
            TextReader.Null, TextWriter.Null, error));
        Assert.NotEmpty(error.ToString());
        Assert.False(Directory.Exists(At("app")));
    }

    [Fact]
    public void NeverMixExplicitRegistryWithBundledPackages()
    {
        Publish("other", "1.0.0", "export func number() { return 7; }");
        Assert.Contains("No versions", Fails("app", "install", "series"));
        Assert.False(Directory.Exists(At("app")));
    }

    [Fact]
    public void DirectAndTransitiveImportsUseIndependentPinnedVersionsAndDoNotClobberLocalDependencies()
    {
        Publish("value", "1.0.0", "export func number() { return 7; }");
        Publish("value", "1.1.0", "export func number() { return 20; }");
        Ok("bridge", "init", "bridge");
        Ok("bridge", "install", "value@1.0.0");
        Write("bridge/src/lib.arcticc", """
            import "dep:value" as values;
            import "./impl/double.arcticc" as impl;
            export func answer() { return impl.twice(values.number()); }
            """);
        Write("bridge/src/impl/double.arcticc", "export func twice(x){return x*2;}");
        Write("bridge/src/private.arcticc", "not for publication");
        Ok("bridge", "publish");
        Assert.DoesNotContain("private", File.ReadAllText(At("registry/bridge/0.1.0.json")));

        Write("app/arcticc.json", """{"dependencies":{"own":"local.arcticc"},"custom":{"keep":true}}""");
        Write("app/local.arcticc", "func number() { return 8; }");
        string main = Write("app/src/main.arcticc", """
            import "dep:bridge" as bridge;
            import "dep:value" as values;
            import "dep:own" as local;
            izpisi(bridge.answer() + values.number() + local.number());
            """);
        Ok("app", "add", "bridge");
        Ok("app", "add", "value@1.1.0");
        Run("check", "--strict", main);
        Assert.Equal("42", Run("run", main));
        string list = Ok("app", "list");
        Assert.Contains("bridge@0.1.0 (direct)", list);
        Assert.Contains("value@1.0.0 (transitive)", list);
        Assert.Contains("value@1.1.0 (direct)", list);
        string manifest = File.ReadAllText(At("app/arcticc.json"));
        Assert.True(JsonNode.Parse(manifest)!["custom"]!["keep"]!.GetValue<bool>());
        string pins = File.ReadAllText(At("app/arcticc.lock.json"));
        Write("clone/arcticc.json", manifest);
        Write("clone/arcticc.lock.json", pins);
        Write("clone/local.arcticc", File.ReadAllText(At("app/local.arcticc")));
        string cloneEntry = Write("clone/src/main.arcticc", File.ReadAllText(main));
        Ok("clone", "restore", "--locked");
        Assert.Equal("42", Run("run", cloneEntry));
        Assert.Equal(pins, File.ReadAllText(At("clone/arcticc.lock.json")));

        Directory.Move(At("registry"), At("offline"));
        Ok("app", "remove", "bridge");
        Assert.DoesNotContain("value@1.0.0", Ok("app", "list"));
        Assert.Contains("value@1.1.0 (direct)", Ok("app", "list"));
        Assert.True(ProjectManifest.Load(At("app/arcticc.json")).Dependencies.ContainsKey("own"));
    }

    [Fact]
    public void ChoosesHighestNumericVersionOnlyOnExplicitAddAndRefusesToRepublish()
    {
        Publish("calc", "1.2.0", "export func answer() { return 2; }");
        Publish("calc", "1.10.0", "export func answer() { return 10; }");
        Assert.StartsWith("calc@1.10.0", Ok("app", "search", "alc"));
        Ok("app", "install", "calc");
        Publish("calc", "2.0.0", "export func answer() { return 20; }");
        Ok("app", "install", "--locked");
        Assert.Contains("calc@1.10.0", Ok("app", "list"));
        byte[] before = File.ReadAllBytes(At("registry/calc/2.0.0.json"));
        Write("calc-2.0.0/src/lib.arcticc", "func changed() {}");
        Assert.Contains("already exists", Fails("calc-2.0.0", "publish"));
        Assert.Equal(before, File.ReadAllBytes(At("registry/calc/2.0.0.json")));
        Ok("app", "add", "calc");
        Assert.Contains("calc@2.0.0", Ok("app", "list"));
    }

    [Fact]
    public void RegistryOrInstalledTamperingCannotBeSilentlyReplaced()
    {
        Ok("source", "init", "sum");
        Ok("source", "publish");
        Ok("app", "add", "sum");
        string archive = At("registry/sum/0.1.0.json");
        string pins = File.ReadAllText(At("app/arcticc.lock.json"));
        string original = File.ReadAllText(archive);
        File.AppendAllText(archive, " ");
        Assert.Contains("SHA-256", Fails("app", "restore"));
        Assert.Contains("SHA-256", Fails("app", "restore", "--locked"));
        Assert.Equal(pins, File.ReadAllText(At("app/arcticc.lock.json")));
        File.WriteAllText(archive, original);
        string installed = Write("app/.arcticc/packages/sum/0.1.0/lib.arcticc", "custom edits");
        Assert.Contains("differs", Fails("app", "restore"));
        Assert.Equal("custom edits", File.ReadAllText(installed));
    }

    [Fact]
    public void CyclesAndMissingChildrenAreRejectedBeforeInstallingAnything()
    {
        foreach ((string name, string child) in new[] { ("one", "two"), ("two", "one"), ("other", "missing") })
        {
            Write(name + "/arcticc.json", $$"""{ "packages": { "{{child}}": "0.1.0" } }""");
            Ok(name, "init", name);
            Ok(name, "publish");
        }
        const string original = """{"custom":"keep"}""";
        Write("app/arcticc.json", original);
        Assert.Contains("one@0.1.0 -> two@0.1.0 -> one@0.1.0", Fails("app", "add", "one"));
        Fails("app", "add", "other");
        Assert.False(Directory.Exists(At("app/.arcticc")));
        Assert.False(File.Exists(At("app/arcticc.lock.json")));
        Assert.Equal(original, File.ReadAllText(At("app/arcticc.json")));
    }

    [Theory]
    [InlineData("../out")]
    [InlineData("foo/../outside")]
    [InlineData("aux")]
    [InlineData("nul")]
    [InlineData("x@1.0.0/../../x")]
    [InlineData("x@01.2.3")]
    [InlineData("x@1")]
    [InlineData("x@1.0.0@1.0.0")]
    public void RejectsInvalidPackageIdentifiersWithoutCreatingTheProject(string spec)
    {
        Fails("app", "add", spec);
        Assert.False(Directory.Exists(At("app")));
    }

    [Fact]
    public void RejectsSourceEscapesAndUntrustedArchiveFiles()
    {
        Ok("source", "init", "example");
        Write("source/src/lib.arcticc", """import "../outside.arcticc";""");
        Write("source/outside.arcticc", "izpisi(123);");
        Assert.Contains("inside src/", Fails("source", "publish"));

        const string archive = """
            {"name":"example","version":"0.1.0","packages":{},
             "files":{"lib.arcticc":"izpisi(1);","../../../../outside.arcticc":"izpisi(2);"}}
            """;
        Write("registry/example/0.1.0.json", archive);
        Assert.Contains("Unexpected source", Fails("app", "add", "example@0.1.0"));
        Assert.False(Directory.Exists(At("app")));
    }

    [Fact]
    public void FailsClosedOnLockAndLocalNameConflicts()
    {
        Ok("source", "init", "sum");
        Ok("source", "publish");
        const string original = """{"dependencies":{"sum":"mine.arcticc"}}""";
        Write("app/arcticc.json", original);
        Assert.Contains("local dependency", Fails("app", "add", "sum@0.1.0"));
        Assert.Equal(original, File.ReadAllText(At("app/arcticc.json")));
        Assert.Contains("Missing", Fails("app", "restore", "--locked"));
        Ok("app", "restore");
        string pins = File.ReadAllText(At("app/arcticc.lock.json"));
        Write("app/arcticc.json", """{"packages":{"sum":"0.1.0"}}""");
        Assert.Contains("lock entry", Fails("app", "restore", "--locked"));
        Assert.Equal(pins, File.ReadAllText(At("app/arcticc.lock.json")));
        Assert.False(Directory.Exists(At("app/.arcticc")));
        Write("app/arcticc.lock.json", "{}");
        Fails("app", "restore");
        Assert.Equal("{}", File.ReadAllText(At("app/arcticc.lock.json")));
    }

    [Fact]
    public void PackageCommandsDoNotRunCodeAndRecursiveToolsSkipInstalledSources()
    {
        Publish("lib", "1.0.0", "assert(false);");
        Ok("app", "add", "lib");
        string cached = Write("app/.arcticc/packages/lib/1.0.0/bad.test.arcticc", "assert(false);");
        Write("app/tests/pass.test.arcticc", "assert(true);");
        Assert.Contains("1 passed", Run("test", At("app")));
        Run("fmt", At("app"));
        Assert.Equal("assert(false);", File.ReadAllText(cached));
        Ok("app", "restore", "--locked");
    }

    [Fact]
    public async Task InstallsFromAStaticRegistryOverLoopbackHttp()
    {
        Ok("source", "init", "sum");
        Ok("source", "publish");
        byte[] archive = File.ReadAllBytes(At("registry/sum/0.1.0.json"));
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream connection = client.GetStream();
            using var reader = new StreamReader(connection);
            string? first = await reader.ReadLineAsync(timeout.Token);
            while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }
            await connection.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Length: {archive.Length}\r\nConnection: close\r\n\r\n"), timeout.Token);
            await connection.WriteAsync(archive, timeout.Token);
            return first;
        });
        var result = Invoke("app", $"http://{server.LocalEndpoint}/feed", "add", "sum@0.1.0");
        Assert.True(result.Code == 0, result.Error);
        Assert.Equal("GET /feed/sum/0.1.0.json HTTP/1.1", await request);
        string entry = Write("app/main.arcticc", """import "dep:sum" as sum; izpisi(sum.add(2, 3));""");
        Assert.Equal("5", Run("run", entry));
    }

    private JsonObject CatalogFixture()
    {
        Publish("gauge", "1.0.0", "assert(false); export func reading() { return 73; }");
        var index = JsonNode.Parse(File.ReadAllText(At("registry/index.json")))!;
        const string repository = "https://github.com/example/gauge";
        string revision = new('a', 40);
        var item = new JsonObject
        {
            ["name"] = "gauge", ["version"] = "1.0.0", ["license"] = "MIT",
            ["repository"] = repository, ["author"] = "example", ["revision"] = revision,
            ["source"] = repository + "/tree/" + revision, ["bundled"] = false,
            ["summary"] = "Process pressure measurements.", ["summary_sl"] = "Obdelaj meritve tlaka.",
            ["dependencies"] = new JsonObject(), ["sha256"] = index["gauge@1.0.0"]!.DeepClone()
        };
        Write("registry/catalog.json", new JsonArray(item).ToJsonString());
        return item;
    }

    [Fact]
    public void CommunityLicenseTemplateIsOptInAndNeverOverwritesAnExistingNotice()
    {
        Ok("plain", "init", "plain");
        Assert.False(File.Exists(At("plain/LICENSE")));
        Write("mine/LICENSE", "Keep this notice.");
        Fails("mine", "init", "mine", "--mit-holder", "Test Team");
        Assert.Equal("Keep this notice.", File.ReadAllText(At("mine/LICENSE")));
        Assert.False(File.Exists(At("mine/arcticc.json")));
        Fails("invalid", "init", "bad", "--mit-holder", "B°B");
        Assert.False(Directory.Exists(At("invalid")));
        Directory.CreateDirectory(At("bad/src/lib.arcticc"));
        Fails("bad", "init", "bad", "--mit-holder", "Test Team");
        Assert.False(File.Exists(At("bad/LICENSE")));
        Ok("issued", "init", "issued", "--mit-holder", "Maja Čop");
        Assert.Contains("Maja Čop\n\nPermission is hereby granted", File.ReadAllText(At("issued/LICENSE")));
    }

    [Fact]
    public void CommunitySearchAndInfoResolveMetadataWithoutInstallingOrRunningCode()
    {
        var item = CatalogFixture();
        foreach (var query in new[] { "meritve", "PRESSURE", "Example", "gau" })
            Assert.StartsWith("gauge@1.0.0  Process pressure", Ok("app", "search", query, "--community"));
        Assert.Empty(Ok("app", "search", "absent", "--community"));
        string result = Ok("app", "info", "gauge", "--community");
        Assert.Contains("License: MIT", result);
        Assert.Contains(item["source"]!.ToString(), result);
        Assert.Contains("SHA-256: " + item["sha256"], result);
        Assert.Contains("Module: lib.arcticc", result);
        Assert.Equal(result, Ok("app", "info", "gauge@1.0.0", "--community"));
        Assert.Contains("Dependency: series@1.0.0", Run("pkg", "info", "telemetry", "--bundled"));
        Assert.False(Directory.Exists(At("app")));

        string hash = item["sha256"]!.ToString();
        Assert.Contains("SHA-256", Fails("app", "install", "gauge@1.0.0", "--community", "--sha256", new string('0', 64)));
        Assert.False(Directory.Exists(At("app")));
        Ok("app", "install", "gauge@1.0.0", "--community", "--sha256", hash);
        Ok("app", "restore", "--locked", "--community");
        Assert.Contains(hash, File.ReadAllText(At("app/arcticc.lock.json")));
        File.AppendAllText(At("registry/gauge/1.0.0.json"), " ");
        Assert.Contains("SHA-256", Fails("other", "install", "gauge@1.0.0", "--community"));
        Assert.False(Directory.Exists(At("other")));
    }

    [Theory]
    [InlineData("summary", "Unsafe\u001b[0m")]
    [InlineData("source", "https://example.invalid/")]
    [InlineData("author", "unknown")]
    [InlineData("sha256", "invalid")]
    [InlineData("license", "unknown")]
    [InlineData("revision", "main")]
    [InlineData("repository", "https://github.com/example/..")]
    [InlineData("name", null)]
    public void CommunityRejectsInconsistentOrUnsafeCatalogs(string field, string? value)
    {
        var item = CatalogFixture();
        item[field] = value;
        Write("registry/catalog.json", item.Parent!.ToJsonString());
        Fails("app", "search", "--community");
        Fails("app", "install", "gauge@1.0.0", "--community");
        Assert.False(Directory.Exists(At("app")));
    }

    [Fact]
    public void CommunityRequiresAOneToOneCatalogWithMatchingDependencyPins()
    {
        var item = CatalogFixture();
        Write("registry/catalog.json", "[]");
        Fails("app", "search", "--community");
        Write("registry/catalog.json", new JsonArray(item.DeepClone(), item.DeepClone()).ToJsonString());
        Fails("app", "search", "--community");
        item["dependencies"]!["gauge"] = "1.0.0";
        Write("registry/catalog.json", item.Parent!.ToJsonString());
        Assert.Contains("dependencies differ", Fails("app", "install", "gauge@1.0.0", "--community"));
        Assert.False(Directory.Exists(At("app")));
    }

    [Theory]
    [InlineData("pkg", "info")]
    [InlineData("pkg", "publish", "--community")]
    [InlineData("pkg", "submit", "--dry-run")]
    [InlineData("pkg", "info", "series", "--community", "--bundled")]
    [InlineData("install", "--locked", "--sha256", "abc")]
    [InlineData("install", "series", "--sha256", "abc")]
    [InlineData("install", "series@1.0.0", "--sha256", "abc")]
    public void InvalidRegistryOptionsAreRejectedEarly(params string[] args)
    {
        using var errors = new StringWriter();
        Assert.Equal(2, Program.Run([.. args, "--project", At("nowhere")], TextReader.Null, TextWriter.Null, errors));
        Assert.NotEmpty(errors.ToString());
        Assert.False(Directory.Exists(At("nowhere")));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
