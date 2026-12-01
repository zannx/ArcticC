namespace ArcticC.Tests;

public sealed class LanguageFeaturesTests
{
    [Fact]
    public void ArraysSupportMutationAliasingLengthAndNestedIndexing()
    {
        var result = Run("""
            numbers = [[1, 2], []];
            alias = numbers[0];
            alias[1] = 9;
            izpisi(numbers[0][1] + "," + len(numbers[1]) + "," + (alias == [1, 9]));
            """);

        Assert.Equal(0, result.Code);
        Assert.Equal("9,0,false", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void TypeConstructorsBindFieldsByPositionAndAllowMutation()
    {
        var result = Run("""
            type Point { x; y; }
            p = Point(2, 7);
            alias = p;
            alias.y = 5;
            izpisi(p.x + "," + p.y + "," + (p == alias) + "," + (p == Point(2, 5)));
            """);

        Assert.Equal(0, result.Code);
        Assert.Equal("2,5,true,false", result.Output);
    }

    [Fact]
    public void ImplicitConversionsPreserveStrictBooleanAndEqualityRules()
    {
        var result = Run("""
            izpisi("score=" + "2.5" * 4 + "; bool=" + true + "; char=" + 'X' + "; null=" + null);
            izpisi(";" + ("3" > 2) + ";" + ("3" == 3) + ";" + (-"2"));
            """);

        Assert.Equal(0, result.Code);
        Assert.Equal("score=10.0; bool=true; char=X; null=;true;false;-2", result.Output);
    }

    [Fact]
    public void FallthroughRunsOnlyTheFollowingBodyWithoutEvaluatingItsLabel()
    {
        var result = Run("""
            switch (1) {
                case 1:
                    izpisi("first|");
                    while (true) { fallthrough; }
                case missing():
                    izpisi("second");
                default:
                    missing();
            }
            """);

        Assert.Equal(0, result.Code);
        Assert.Equal("first|second", result.Output);
    }

    [Fact]
    public void AliasedLocalImportsHaveSeparateScopeAndShareModuleStateAcrossAliases()
    {
        var root = Directory.CreateTempSubdirectory("arcticc-namespaces-");
        string entry = Path.Combine(root.FullName, "main.arcticc");
        string library = Path.Combine(root.FullName, "counter.arcticc");
        try
        {
            File.WriteAllText(library, """
                count = 0;
                func next() { count = count + 1; return count; }
                type Counter { value; }
                """);
            File.WriteAllText(entry, """
                count = 100;
                import "./counter.arcticc" as one;
                import "counter.arcticc" as two;
                import "./counter.arcticc" as one;
                value = two.Counter(one.next() + two.next());
                izpisi(count + "," + one.count + "," + value.value);
                """);

            var result = RunCommand(["run", entry], "");

            Assert.Equal(0, result.Code);
            Assert.Equal("100,2,3", result.Output);
        }
        finally
        {
            File.Delete(library);
            File.Delete(entry);
            root.Delete();
        }
    }

    [Theory]
    [InlineData("a = [1]; izpisi(a[1]);", "index")]
    [InlineData("a = [1]; a[-1] = 2;", "index")]
    [InlineData("a = [1]; izpisi(a[0.5]);", "index")]
    [InlineData("type P { x; } a = P(1); a.y = 2;", "y")]
    [InlineData("type P { x; } P();", "expects")]
    [InlineData("type P { x; x; }", "x")]
    [InlineData("fallthrough;", "fallthrough")]
    [InlineData("""izpisi("2e1" * 1);""", "numbers")]
    [InlineData("""import "std:math" as math; izpisi(clamp(2, 0, 1));""", "clamp")]
    [InlineData("""import "std:math" as math; math.pi = 3;""", "pi")]
    public void ReportsUnsupportedOperationsAsLanguageErrors(string program, string message)
    {
        var result = Run(program);

        Assert.Equal(1, result.Code);
        Assert.Contains(message, result.Error, StringComparison.OrdinalIgnoreCase);
    }

    private static (int Code, string Output, string Error) Run(string source) =>
        RunCommand(["run", "-"], source);

    private static (int Code, string Output, string Error) RunCommand(string[] args, string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = Program.Run(args, input, output, error);
        return (code, output.ToString(), error.ToString());
    }
}
