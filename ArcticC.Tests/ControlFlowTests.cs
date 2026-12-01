using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class ControlFlowTests
{
    [Fact]
    public void ForContinuesThroughIncrementAndBreakStopsBeforeIncrement()
    {
        const string program = """
            for (i = 0; i < 8; i = i + 1) {
                if (i % 2 == 0) { continue; }
                else if (i == 5) { break; }
                izpisi(i);
            }
            izpisi(i);
            """;

        Assert.Equal("135", Run(program));
    }

    [Fact]
    public void ForAllowsOmittedClausesAndFunctionCallsInItsHeader()
    {
        const string program = """
            i = 0;
            func start() { izpisi("I"); }
            func next() { izpisi("S"); i = i + 1; }
            for (start(); ; next()) {
                if (i == 2) { break; }
                izpisi(i);
            }
            for (; false; ) { missing(); }
            for (;;) { break; }
            """;

        Assert.Equal("I0S1S", Run(program));
    }

    [Fact]
    public void WhileContinuesAndBreaksAtTheNearestLoop()
    {
        const string program = """
            outer = 0;
            while (outer < 2) {
                outer = outer + 1;
                inner = 0;
                while (inner < 4) {
                    inner = inner + 1;
                    if (inner == 1) { continue; }
                    if (inner == 3) { break; }
                    izpisi(inner);
                }
                izpisi("|");
            }
            """;

        Assert.Equal("2|2|", Run(program));
    }

    [Fact]
    public void ElseIfOnlyEvaluatesTheSelectedBranch()
    {
        const string program = """
            if (false) { missing(); }
            else if (true) { izpisi("yes"); }
            else if (missing()) {}
            else { missing(); }
            """;

        Assert.Equal("yes", Run(program));
    }

    [Fact]
    public void SwitchEvaluatesTheSubjectOnceAndExecutesOnlyTheFirstMatchingArm()
    {
        const string program = """
            calls = 0;
            func subject() { calls = calls + 1; return 2; }
            switch (subject()) {
                default: missing();
                case "2": missing();
                case 1 + 1: izpisi("match");
                case missing(): missing();
            }
            izpisi(calls);
            """;

        Assert.Equal("match1", Run(program));
    }

    [Fact]
    public void SwitchHandlesDefaultNullAndUnmatchedValues()
    {
        const string program = """
            switch (null) {
                default: missing();
                case null: izpisi("null|");
            }
            switch (true) {
                case 1: missing();
                default: izpisi("default");
            }
            switch (42) { case 0: missing(); }
            """;

        Assert.Equal("null|default", Run(program));
    }

    [Fact]
    public void SwitchConsumesBreakAndPassesContinueToTheEnclosingLoop()
    {
        const string program = """
            for (i = 0; i < 3; i = i + 1) {
                switch (i) {
                    case 0: continue;
                    case 1: izpisi("one|"); break;
                    default: izpisi("default|");
                }
                izpisi("tail|");
            }
            """;

        Assert.Equal("one|tail|default|tail|", Run(program));
    }

    [Fact]
    public void ReturnPassesThroughSwitchAndFor()
    {
        const string program = """
            func find() {
                for (i = 0; i < 5; i = i + 1) {
                    switch (i) { case 2: return i; }
                }
                return -1;
            }
            izpisi(find());
            """;

        Assert.Equal("2", Run(program));
    }

    [Theory]
    [InlineData("false and missing()", "false")]
    [InlineData("true or missing()", "true")]
    [InlineData("not false && true", "true")]
    [InlineData("not true == false", "true")]
    [InlineData("true xor true and false", "true")]
    [InlineData("true or true xor true", "true")]
    [InlineData("true xor true", "false")]
    [InlineData("false xor true", "true")]
    [InlineData("null == null", "true")]
    [InlineData("null != false", "true")]
    [InlineData("null", "")]
    public void EvaluatesBooleanKeywordsAndNull(string expression, string expected) =>
        Assert.Equal(expected, Run($"izpisi({expression});"));

    [Fact]
    public void NullEqualsTheResultOfAFunctionThatReturnsNoValue()
    {
        Assert.Equal("true", Run("func noValue() {} izpisi(noValue() == null);"));
    }

    [Theory]
    [InlineData("false xor missing();", "Unknown function")]
    [InlineData("true xor 1;", "requires boolean values")]
    [InlineData("not null;", "requires boolean values")]
    [InlineData("true and null;", "requires boolean values")]
    [InlineData("for (; null; ) {}", "for condition must be a boolean")]
    public void ReportsTypeOrRuntimeErrors(string program, string message)
    {
        LanguageException error = Assert.Throws<LanguageException>(() => Run(program));
        Assert.Contains(message, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, error.Span.Line);
    }

    [Theory]
    [InlineData("break;", "break")]
    [InlineData("continue;", "continue")]
    [InlineData("if (false) { break; }", "break")]
    [InlineData("switch (1) { case 1: continue; }", "continue")]
    [InlineData("while (false) { func f() { continue; } }", "continue")]
    [InlineData("switch (1) { case 1: func f() { break; } }", "break")]
    [InlineData("switch (1) { default: default: }", "default")]
    [InlineData("switch (1) { case 1 izpisi(1); }", ":")]
    [InlineData("switch (1) {}", "at least one")]
    public void RejectsInvalidControlFlowDuringParsing(string program, string message)
    {
        LanguageException error = Assert.Throws<LanguageException>(() => Parser.Parse(Lexer.Tokenize(program)));
        Assert.Contains(message, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, error.Span.Line);
        Assert.True(error.Span.Column > 0);
    }

    private static string Run(string source)
    {
        using var output = new StringWriter();
        new Interpreter(output).Execute(Parser.Parse(Lexer.Tokenize(source)));
        return output.ToString();
    }
}
