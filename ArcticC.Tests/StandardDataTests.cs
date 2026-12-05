namespace ArcticC.Tests;

public sealed class StandardDataTests
{
    internal const string RoundTripSource = """
        import "std:json" as json;
        import "std:csv" as csv;
        import "std:xml" as xml;
        import "std:yaml" as yaml;

        data = json.parse("{\"items\":[true,null,1.25e2,\"\\uD83C\\uDF0D\"]}");
        assert(data["items"][0] == true);
        assert(data["items"][1] == null);
        assert(data["items"][2] == 125);
        assert(json.parse(json.stringify(data))["items"][3] == "🌍");
        large = json.parse("9223372036854775807");
        assert(json.parse(json.stringify(large)) == large);

        rows = csv.parse("name,note\r\n\"Ana, A.\",\"one\nline, \"\"then another\"\"\"\r\n");
        assert(len(rows) == 2);
        assert(rows[1][0] == "Ana, A.");
        assert(csv.parse(csv.stringify(rows))[1][1] == "one\nline, \"then another\"");
        assert(len(csv.parse("")) == 0);

        node = xml.parse("<r key=\"a &amp; b\">before<x/>after</r>");
        assert(node["children"][1]["name"] == "x");
        assert(node["attributes"]["key"] == "a & b");
        assert(xml.parse(xml.stringify(node))["children"][2] == "after");

        settings = yaml.parse("items:\n  - name: 'Ana #1' # comment\n    enabled: true\n  - name: Bor\n    enabled: false\n");
        assert(settings["items"][0]["enabled"] == true);
        assert(yaml.parse(yaml.stringify(settings))["items"][1]["name"] == "Bor");
        izpisi("ok");
        """;

    [Fact]
    public void TextFormatsRoundTripNestedValuesAndEscapedText()
    {
        var result = Run(RoundTripSource);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("ok", result.Output);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("""import "std:json" as format; format.parse("[1,]");""", "json.parse")]
    [InlineData("""import "std:csv" as format; format.parse("\"unclosed");""", "csv.parse")]
    [InlineData("""import "std:xml" as format; format.parse("<!DOCTYPE x><x/>");""", "xml.parse")]
    [InlineData("""import "std:yaml" as format; format.parse("value: &anchor text");""", "yaml.parse")]
    public void MalformedOrUnsupportedInputRaisesALanguageDiagnostic(string source, string operation)
    {
        var result = Run(source);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(operation, result.Error, StringComparison.Ordinal);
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
