using System.Globalization;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class LanguageTests
{
    [Theory]
    [InlineData("if (1 == 2) { izpisi(\"wrong\"); } else { izpisi(\"correct\"); }", "correct")]
    [InlineData("if (1 == 1) { izpisi(\"correct\"); } else { izpisi(\"wrong\"); }", "correct")]
    [InlineData("if (1 == \"1\") { izpisi(\"wrong\"); } else { izpisi(\"correct\"); }", "correct")]
    [InlineData("if (true) { if (false) {} else { izpisi(1); } } else { izpisi(2); }", "1")]
    [InlineData("x = 1 + 2 * 3; izpisi(x);", "7")]
    [InlineData("izpisi((1 + 2) * -3);", "-9")]
    [InlineData("izpisi(8 / 4 / 2);", "1")]
    [InlineData("result = print(\"Živjo\"); izpisi(\"|\"); print(42); print(result == null);", "Živjo|42true")]
    [InlineData("result = print(\"Živjo\", 42, true, null, \"\"); izpisi(\"|\", result == null);", "Živjo,42,true,,|,true")]
    [InlineData("func trace(value) { print(value); return value; } print(trace(1), trace(2), trace(3));", "1231,2,3")]
    [InlineData("func print(a, b) { return a + b; } izpisi(print(2, 3));", "5")]
    [InlineData("#jezik sl\nlokalno x = izpiši(\"Živjo\", res, 3); izpisi(x == nič);", "Živjo,true,3true")]
    [InlineData("func print(a, b) { return a + b; } izpiši(print(2, 3), false);", "5,false")]
    [InlineData("izpiši(\"izpisi\", \"izpiši\"); izpisi(\"|\"); print(\"ok\");", "izpisi,izpiši|ok")]
    [InlineData("izpisi(\"cost $5: [a]\\nnext \\\"line\\\"\");", "cost $5: [a]\nnext \"line\"")]
    [InlineData("° legacy comment °\nčrka = 'ž';\tizpisi(črka);", "ž")]
    [InlineData("če = 1; sicer = 2; dokler = 4; vrni = 8; in = 16; izpisi(če + sicer + dokler + vrni + in);", "31")]
    [InlineData("#jezik sl\nfunkcija = 40; izključni_ali = 2; izpisi(funkcija + izključni_ali);", "42")]
    [InlineData("x = 1; func step(n) { return x + n; } izpisi(step(5));", "6")]
    [InlineData("x = 1; func step(x) { x = x + 1; return x; } izpisi(step(8)); izpisi(x);", "91")]
    [InlineData("x = 1; func step() { x = x + 1; } step(); izpisi(x);", "2")]
    [InlineData("func f(a, b) { if (true) { return a - b; } izpisi(\"unreachable\"); } izpisi(f(9, 2));", "7")]
    [InlineData("a = 9; func f(a, b) { return a * 10 + b; } izpisi(f(1, a));", "19")]
    [InlineData("func trace(x) { izpisi(x); return x; } func difference(a, b) { return a - b; } izpisi(difference(trace(8), trace(3)));", "835")]
    public void EvaluatesProgram(string source, string expected) =>
        Assert.Equal(expected, Run(source));

    [Fact]
    public void EvaluatesSlovenianControlFlowAndBooleanAliases()
    {
        const string program = """
            ° Slovenski primer °
            #jezik sl
            tip Rezultat { vrednost; }
            func vsota(meja) {
                s = 0;
                za (i = 0; i < meja; i = i + 1) {
                    če (neres ali i == 1) { nadaljuj; }
                    sicer če (i == 4 in ne neres) { prekini; }
                    s = s + i;
                }
                dokler (s < 8) { s = s + 1; }
                vrni Rezultat(s);
            }
            če ((res xor neres) in nič == null) {
                izberi (vsota(8).vrednost) {
                    primer 8: izpisi("A"); preidi;
                    primer 9: izpisi("B");
                    privzeto: izpisi("C");
                }
            }
            """;

        Assert.Equal("AB", Run(program));
    }

    [Theory]
    [InlineData("\r\n  izpisi(\"unfinished);", 2, 10)]
    [InlineData("x = 1", 1, 6)]
    [InlineData("x = @;", 1, 5)]
    [InlineData("func f(a, a) {}", 1, 11)]
    public void ReportsLocationForInvalidSource(string source, int line, int column)
    {
        LanguageException error = Assert.Throws<LanguageException>(() => Run(source));
        Assert.Equal(new SourceSpan(line, column), error.Span);
    }

    [Theory]
    [InlineData("izpisi(missing);", "Unknown variable 'missing'")]
    [InlineData("missing();", "Unknown function 'missing'")]
    [InlineData("print();", "expects 1 argument(s), got 0")]
    [InlineData("izpisi();", "expects 1 argument(s), got 0")]
    [InlineData("izpiši();", "expects 1 argument(s), got 0")]
    [InlineData("izpiši(a: 2);", "does not accept named arguments")]
    [InlineData("func izpiši(a) { return a; }", "'izpiši' is already defined")]
    [InlineData("type izpiši { x; }", "'izpiši' is already defined")]
    [InlineData("func f(x) {} f();", "expects 1 argument")]
    [InlineData("func f(x) {} f(1, 2);", "expects 1 argument(s), got 2")]
    [InlineData("func f() { hidden = 1; } f(); izpisi(hidden);", "Unknown variable 'hidden'")]
    [InlineData("izpisi(1 / 0);", "Cannot divide by zero")]
    [InlineData("if (1) {}", "must be a boolean")]
    [InlineData("return;", "only valid inside a function")]
    [InlineData("func f() { f(); } f();", "Maximum function call depth")]
    public void ReportsRuntimeErrors(string source, string expected)
    {
        LanguageException error = Assert.Throws<LanguageException>(() => Run(source));
        Assert.Contains(expected, error.Message);
        Assert.True(error.Span.Line > 0);
    }

    [Fact]
    public void UsesInvariantDecimalSyntaxAndOutput()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sl-SI");
            Assert.Equal("1.75", Run("x = 1.5; izpisi(x + 0.25);"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TokenPositionsPreserveWindowsLineEndings()
    {
        IReadOnlyList<Token> tokens = Lexer.Tokenize("x = 1;\r\n  y = 2;");

        Token identifier = Assert.Single(tokens, token => token.Lexeme == "y");
        Assert.Equal(TokenKind.Identifier, identifier.Kind);
        Assert.Equal(new SourceSpan(2, 3), identifier.Span);
        Assert.Equal(TokenKind.EndOfFile, tokens[^1].Kind);
        Assert.Equal(new SourceSpan(2, 9), tokens[^1].Span);
    }

    [Fact]
    public void HighlightsLocalizedSourceAtItsOriginalOffsets()
    {
        const string source = "° prvi\r\ndrugi °\r\n#jezik sl \t\r\nče (1.5 >= 1 in res xor neres) { vrni \"ž\"; }";
        var highlights = Lexer.Highlight(source);

        Assert.Equal(
            [
                ("° prvi\r\ndrugi °", HighlightKind.Comment),
                ("#jezik sl", HighlightKind.Directive),
                ("če", HighlightKind.Keyword),
                ("(", HighlightKind.Punctuation),
                ("1.5", HighlightKind.Number),
                (">=", HighlightKind.Operator),
                ("1", HighlightKind.Number),
                ("in", HighlightKind.Keyword),
                ("res", HighlightKind.Keyword),
                ("xor", HighlightKind.Keyword),
                ("neres", HighlightKind.Keyword),
                (")", HighlightKind.Punctuation),
                ("{", HighlightKind.Punctuation),
                ("vrni", HighlightKind.Keyword),
                ("\"ž\"", HighlightKind.String),
                (";", HighlightKind.Punctuation),
                ("}", HighlightKind.Punctuation),
            ],
            highlights.Select(span => (source.Substring(span.Start, span.Length), span.Kind)));
        Assert.Equal(source.IndexOf("če", StringComparison.Ordinal), highlights[2].Start);
    }

    [Fact]
    public void ContinuesHighlightingAfterIncompleteOrInvalidCode()
    {
        const string source = "če = \"nedokončan\\\r\n@ &\r\nfunc vrni() { return 'a'; }\r\n°nedokončan";
        var highlights = Lexer.Highlight(source);

        Assert.Equal(
            [
                ("=", HighlightKind.Operator),
                ("\"nedokončan\\", HighlightKind.String),
                ("@", HighlightKind.Invalid),
                ("&", HighlightKind.Invalid),
                ("func", HighlightKind.Keyword),
                ("(", HighlightKind.Punctuation),
                (")", HighlightKind.Punctuation),
                ("{", HighlightKind.Punctuation),
                ("return", HighlightKind.Keyword),
                ("'a'", HighlightKind.String),
                (";", HighlightKind.Punctuation),
                ("}", HighlightKind.Punctuation),
                ("°nedokončan", HighlightKind.Comment),
            ],
            highlights.Select(span => (source.Substring(span.Start, span.Length), span.Kind)));
        Assert.Throws<LanguageException>(() => Lexer.Tokenize(source));
    }

    [Fact]
    public void RepeatedExecutionStartsWithFreshVariables()
    {
        using var output = new StringWriter();
        var interpreter = new Interpreter(output);
        interpreter.Execute(Parse("x = 5;"));
        LanguageException error = Assert.Throws<LanguageException>(
            () => interpreter.Execute(Parse("izpisi(x);")));
        Assert.Contains("Unknown variable 'x'", error.Message);
    }

    [Theory]
    [InlineData("hello.arcticc", "Hello, world!\n")]
    [InlineData("function-arguments.arcticc", "Zvezek: 18.3 EUR\nPisalo: 4.88 EUR\n")]
    [InlineData("math-library.arcticc", "clamp(12, 10, 0) = 10\nlerp(10, 20, 0.25) = 12.50\nsin(90 degrees) = 1\n")]
    [InlineData("language-features.arcticc", "Tocki: 2\nA: 1, 5\nB: 7, 3\n")]
    [InlineData("collections.arcticc", "Ana: 3\nJan: 2\nMaja: 4\nOstalo igralcev: 2\n")]
    [InlineData("fibonacci.arcticc", "0 1 1 2 3 5 8 13 21 34 \n")]
    [InlineData("Example0.arcticc", "Pain has a value of: 2\nPain has a value of: 3\nPain has a value of: 4\nThe end!\nVariable Stevilo has a value of: -3\nHM is equals to: 6")]
    [InlineData("kite.arcticc", "   *\n  ***\n *****\n*******\n*******\n *****\n  ***\n   *\n")]
    public void MatchesExampleOutput(string file, string expected) =>
        Assert.Equal(expected, Run(ReadExample(file)));

    [Fact]
    public void DrawsStarsExample()
    {
        string expected = string.Concat(Enumerable.Range(0, 51)
            .Select(i => new string(' ', 50 - i) + new string('*', 2 * i + 1) + "\n"));
        Assert.Equal(expected, Run(ReadExample("Stars.arcticc")));
    }

    [Fact]
    public void RunsSineApproximationExample()
    {
        decimal result = decimal.Parse(Run(ReadExample("sin.arcticc")), CultureInfo.InvariantCulture);
        Assert.InRange(result, 0.92m, 0.93m);
    }

    private static string ReadExample(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", file));

    private static string Run(string source)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        new Interpreter(output).Execute(Parse(source));
        return output.ToString();
    }

    private static IReadOnlyList<Statement> Parse(string source) =>
        Parser.Parse(Lexer.Tokenize(source));
}
