using System.Globalization;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class MathTests
{
    [Theory]
    [InlineData("sin(0)", "0")]
    [InlineData("cos(0)", "1")]
    [InlineData("sqrt(2.25)", "1.5")]
    [InlineData("pow(2, 8)", "256")]
    [InlineData("pow(-2, -3)", "-0.125")]
    [InlineData("pow(-1, 79228162514264337593543950335)", "-1")]
    [InlineData("abs(-1.25)", "1.25")]
    [InlineData("abs(-79228162514264337593543950335)", "79228162514264337593543950335")]
    [InlineData("floor(-1.25)", "-2")]
    [InlineData("2 + 5 % 3 * 4", "10")]
    [InlineData("-5 % 3", "-2")]
    [InlineData("1 + 2 < 4 == true", "true")]
    [InlineData("2 <= 2 && 2 >= 2 && 3 > 2 && 1 != 2", "true")]
    [InlineData("true || false && false", "true")]
    [InlineData("!false && true", "true")]
    [InlineData("true || missing()", "true")]
    [InlineData("false && missing()", "false")]
    [InlineData("1 != \"1\"", "true")]
    public void EvaluatesMathAndLogicalOperators(string expression, string expected) =>
        Assert.Equal(expected, Run($"izpisi({expression});"));

    [Fact]
    public void TrigonometricFunctionsUseRadians()
    {
        string value = Run("izpisi(sin(0.5));");
        decimal result = decimal.Parse(value, CultureInfo.InvariantCulture);

        Assert.InRange(result, 0.47942553860m, 0.47942553861m);
    }

    [Fact]
    public void WhileReevaluatesTheConditionAndKeepsAssignmentsInScope()
    {
        const string program = """
            counter = 0;
            sum = 0;
            while (counter < 5) {
                counter = counter + 1;
                sum = sum + counter;
            }
            while (false) { missing(); }
            izpisi(sum);
            """;

        Assert.Equal("15", Run(program));
    }

    [Fact]
    public void ReturnInsideWhileExitsTheFunction()
    {
        const string program = """
            func find() {
                i = 0;
                while (i < 10) {
                    if (i == 3) { return i; }
                    i = i + 1;
                }
                return -1;
            }
            izpisi(find());
            """;

        Assert.Equal("3", Run(program));
    }

    [Fact]
    public void UserDefinedFunctionCanShadowMathBuiltin()
    {
        Assert.Equal("07", Run("izpisi(sin(0)); func sin() { return 7; } izpisi(sin());"));
    }

    [Fact]
    public void TerminalEscapeAndZeroDelayAreAvailable()
    {
        Assert.Equal("\u001b[H", Run("""izpisi("\e[H"); sleep(0);"""));
    }

    [Theory]
    [InlineData("sqrt(-1);", "undefined")]
    [InlineData("pow(-2, 0.5);", "undefined")]
    [InlineData("pow(0, -1);", "undefined")]
    [InlineData("pow(10, 29);", "outside the decimal range")]
    [InlineData("pow(10, 1000);", "outside the decimal range")]
    [InlineData("pow(2);", "expects 2 argument")]
    [InlineData("sin(true);", "must be a number")]
    [InlineData("izpisi(5 % 0);", "zero divisor")]
    [InlineData("izpisi(true <= false);", "requires numbers")]
    [InlineData("izpisi(true && 7);", "requires boolean values")]
    [InlineData("izpisi(!0);", "requires boolean values")]
    [InlineData("while (1) {}", "while condition must be a boolean")]
    [InlineData("sleep(-1);", "whole number")]
    [InlineData("sleep(1.5);", "whole number")]
    [InlineData("sleep(60001);", "whole number")]
    public void ReportsMathErrors(string program, string message)
    {
        var error = Assert.Throws<LanguageException>(() => Run(program));
        Assert.Contains(message, error.Message);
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
