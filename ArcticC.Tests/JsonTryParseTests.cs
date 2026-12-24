namespace ArcticC.Tests;

public sealed class JsonTryParseTests
{
    internal const string Source = """
        import "std:json" as json;

        if (len(args()) > 0) {
            if (args()[0] == "strict") {
                json.parse("[1,]");
            } else {
                json.tryParse(42);
            }
        }

        func checkInvalid(text) {
            result = json.tryParse(text);
            assert(result.ok == false);
            assert(result.value == null);
            assert(result.error != null and result.error != "");
        }

        checkInvalid("");
        checkInvalid("true false");
        checkInvalid("{\"a\": [1,]}");
        checkInvalid("{\"a\" 1}");
        checkInvalid("{\"a\":2 \"b\":3}");
        checkInvalid("[1 2]");
        checkInvalid("{\"bad\\u12xz\": 1}");
        checkInvalid("\"line\nbreak\"");
        checkInvalid("\"\\uD800\\u0000\"");
        checkInvalid("\"\\uD800\"");
        checkInvalid("1.");
        checkInvalid("1e");
        checkInvalid("1e100");
        nested = "null";
        for (i = 0; i < 65; i = i + 1) {
            nested = "[" + nested + "]";
            checkInvalid("[\"text\", {\"unfinished\": \"value");
        }
        checkInvalid(nested);

        empty = json.tryParse("null");
        assert(empty.ok and empty.value == null and empty.error == null);
        parsed = json.tryParse("{\"items\":[false, 1.25e2, \"\\uD83C\\uDF0D\"]}");
        assert(parsed.ok and parsed.error == null);
        assert(parsed.value["items"][0] == false);
        assert(parsed.value["items"][1] == 125);
        assert(parsed.value["items"][2] == "🌍");
        print("ok");
        """;

    [Fact]
    public void TryParseRecoversAndDistinguishesJsonNullFromFailure()
    {
        var result = Run(Source);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("ok", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void NamedTextArgumentAndRepeatedCallsKeepResultsSeparate()
    {
        var result = Run("""
            import "std:json" as json;
            result = json.tryParse(text: "42");
            failed = json.tryParse("{");
            assert(result.ok and not failed.ok);
            print(result.value);
            """);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("42", result.Output);
    }

    [Fact]
    public void TryParseRetainsTypeDiagnostics()
    {
        var result = Run("""import "std:json" as json; json.tryParse(42);""");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("json.tryParse", result.Error, StringComparison.Ordinal);
        Assert.Contains("string", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    private static (int ExitCode, string Output, string Error) Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["run", "-"], input, output, error, false);
        return (exitCode, output.ToString(), error.ToString());
    }
}

public sealed partial class NativeCompilerTests
{
    [WithTestGcc]
    public async Task HostedJsonTryParseRecoversAndKeepsStrictDiagnostics()
    {
        using var scratch = new ScratchDirectory();
        string source = scratch.Write("parse.arcticc", JsonTryParseTests.Source);
        string target = Path.Combine(scratch.Path, "parse.exe");
        var compiled = Compile("--gcc", Environment.GetEnvironmentVariable("ARCTICC_TEST_GCC")!,
            source, "-o", target);
        Assert.True(compiled.ExitCode == 0, compiled.Error);

        var result = await RunNative(target, scratch.Path);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("ok", result.Output);
        Assert.Empty(result.Error);

        var strict = await RunNative(target, scratch.Path, null, "strict");
        Assert.Equal(1, strict.ExitCode);
        Assert.Contains("JSON", strict.Error, StringComparison.Ordinal);

        var wrongType = await RunNative(target, scratch.Path, null, "wrong-type");
        Assert.Equal(1, wrongType.ExitCode);
        Assert.Contains("json.tryParse", wrongType.Error, StringComparison.Ordinal);
        Assert.Contains("string", wrongType.Error, StringComparison.OrdinalIgnoreCase);
    }
}
