namespace ArcticC.Tests;

public sealed class CollectionTests
{
    [Fact]
    public void ListsGrowAndCanBeMutatedThroughAnAlias()
    {
        var result = Run("""
            values = list();
            izpisi((pop(values) == null) + "|" + push(values, 3));
            alias = values;
            push(alias, "second");
            alias[0] = 9;
            izpisi("|" + len(values) + "|" + values[0] + "|" + pop(values));
            izpisi("|" + (alias == values) + "|" + (alias == list()));
            """);

        Assert.Equal(0, result.Code);
        Assert.Empty(result.Error);
        Assert.Equal("true|1|2|9|second|true|false", result.Output);
    }

    [Fact]
    public void DictionariesDistinguishAbsentKeysFromNullValuesAndReturnAKeySnapshot()
    {
        var result = Run("""
            values = dict();
            name = "Živ" + "jo";
            values[name] = null;
            names = keys(values);
            izpisi((values["missing"] == null) + "|" + has(values, name));
            izpisi("|" + remove(values, name) + "|" + remove(values, name));
            values["Other"] = 2;
            values["other"] = 3;
            izpisi("|" + len(values) + "|" + len(names) + "|" + names[0]);
            izpisi("|" + values["Other"] + "|" + values["other"]);
            """);

        Assert.Equal(0, result.Code);
        Assert.Empty(result.Error);
        Assert.Equal("true|true|true|false|2|1|Živjo|2|3", result.Output);
    }

    [Theory]
    [InlineData("data = list(); data[0] = izpisi(\"wrong\");", "index")]
    [InlineData("data = dict(); data[1] = izpisi(\"wrong\");", "string")]
    [InlineData("data = dict(); izpisi(data['x']);", "string")]
    [InlineData("data = list(); push(data, 7); data[0] = pop(data);", "index")]
    [InlineData("push([1], 2);", "list")]
    public void InvalidCollectionOperationsProduceDiagnostics(string source, string message)
    {
        var result = Run(source);

        Assert.Equal(1, result.Code);
        Assert.Empty(result.Output);
        Assert.Contains(message, result.Error, StringComparison.OrdinalIgnoreCase);
    }

    private static (int Code, string Output, string Error) Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["run", "-"], input, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}
