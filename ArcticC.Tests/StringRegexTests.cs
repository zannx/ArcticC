namespace ArcticC.Tests;

public sealed class StringRegexTests
{
    internal const string Source = """
        import "std:string" as str;

        if (len(args()) > 0) {
            str.regexMatch("ABC", args()[0]);
        }

        assert(str.regexIsMatch("SI-42", "^[A-Z]+-\\d\\d$"));
        assert(not str.regexIsMatch("xSI-42", "^[A-Z]+-\\d\\d$"));
        assert(str.regexMatch("Živa 42, čaj 7", "\\d+") == "42");
        assert(str.regexMatch("Živa", "\\d+") == null);
        assert(str.regexMatch("[x]", "\\[.\\]") == "[x]");
        assert(str.regexMatch("čšž🌍", "[č-ž]+.$") == "čšž🌍");
        assert(str.regexMatch("🙂\n", ".+") == "🙂");
        assert(not str.regexIsMatch("\n", "."));
        assert(str.regexMatch("a\0b", "\0.") == "\0b");
        assert(str.regexMatch("ž_\t9", "\\W\\w\\s\\d$") == "ž_\t9");
        assert(str.regexMatch("42-Ž", "[^\\d-]+") == "Ž");
        assert(str.regexMatch("xcats cat scatter", "\\bcat\\b") == "cat");
        assert(str.regexMatch("category", "cat\\B") == "cat");
        assert(str.regexMatch("ab", "(?:a|ab)") == "a");
        assert(str.regexMatch("ab", "(?:ab|a)") == "ab");
        assert(str.regexMatch("a12b34b", "a.+?b") == "a12b");
        assert(str.regexMatch("123456", "\\d{2,4}") == "1234");
        assert(not str.regexIsMatch("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "(a+)+b$"));

        groups = str.regexGroups("Ana-42", "(Ana|Bor)-(\\d+)(!)?");
        assert(len(groups) == 4);
        assert(groups[0] == "Ana-42" and groups[1] == "Ana" and groups[2] == "42");
        assert(groups[3] == null);
        assert(str.regexGroups("...", "(\\d+)") == null);
        assert(str.regexGroups("aaab", "(a*)ab")[1] == "aa");
        branch = str.regexGroups("ac", "(a(b)|ac)");
        assert(branch[1] == "ac" and branch[2] == null);

        matches = str.regexMatches("a1 23 b4", "\\d+");
        assert(len(matches) == 3);
        assert(matches[0] == "1" and matches[1] == "23" and matches[2] == "4");
        assert(len(str.regexMatches("none", "\\d")) == 0);
        assert(len(str.regexMatches("🌍x", "")) == 3);
        assert(str.regexReplace("🌍x", "", "|") == "|🌍|x|");
        assert(str.regexReplace("no digits", "\\d+", "!") == "no digits");
        assert(str.regexReplace("A-1 B-22", "([A-Z])-(\\d+)", "$2:$1/$$/$0") == "1:A/$/A-1 22:B/$/B-22");
        assert(str.regexReplace("A B!", "([AB])(!)?", "$2$1") == "A !B");
        assert(str.regexReplace("A", "(A)", "$10$") == "$10$");

        fields = str.regexSplit(",,ena;  dve,", "[,;]\\s*");
        assert(len(fields) == 5);
        assert(fields[0] == "" and fields[1] == "" and fields[2] == "ena" and fields[3] == "dve" and fields[4] == "");
        fields = str.regexSplit("🌍x", "");
        assert(len(fields) == 4 and fields[0] == "" and fields[1] == "🌍" and fields[2] == "x" and fields[3] == "");
        print("regex ok");
        """;

    [Fact]
    public void RegexMatchesCapturesReplacesAndSplitsUnicodeText()
    {
        var result = Run(Source);

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("regex ok", result.Output);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("[")]
    [InlineData("(abc")]
    [InlineData("[z-a]")]
    [InlineData("*abc")]
    [InlineData("a{3,2}")]
    public void InvalidPatternsRaiseLanguageDiagnostics(string pattern)
    {
        var result = Run($"""
            import "std:string" as str;
            str.regexMatch("source", "{pattern}");
            """);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("regex", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StringLibraryRetainsUnaliasedImports()
    {
        var result = Run("""
            import "std:string";
            print(regexMatch(trim("  x42  "), "\\d+"));
            """);

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("42", result.Output);
        Assert.Empty(result.Error);
    }

    private static (int ExitCode, string Output, string Error) Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["run", "-"], input, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}
