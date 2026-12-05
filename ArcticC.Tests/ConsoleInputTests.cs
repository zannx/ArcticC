using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class ConsoleInputTests
{
    [Fact]
    public void ReadLineAndPreberiFlushBeforeEachReadAndShareTheInputThroughEof()
    {
        using var output = new FlushTrackingWriter();
        using var input = new FlushObservingReader("one\r\ntwo\n\rthree\r", output);
        var interpreter = new Interpreter(output, input);

        interpreter.Execute(Parse("""
            izpisi("prompt> ");
            first = readLine();
            second = preberi();
            blank = preberi();
            third = readLine();
            eof = readLine();
            izpisi(first + "|" + second + "|" + blank + "|" + third + "|" + (eof == null));
            """));

        Assert.Equal("prompt> one|two||three|true", output.ToString());
        Assert.Equal(5, input.FlushCounts.Count);
        Assert.All(input.FlushCounts, count => Assert.True(count > 0));
        Assert.True(input.FlushCounts.SequenceEqual(input.FlushCounts.Order()));
        Assert.Equal(5, input.FlushCounts.Distinct().Count());
    }

    [Theory]
    [InlineData("preberi")]
    [InlineData("readLine")]
    public void ConsoleInputAliasesRequireZeroArguments(string name)
    {
        using var output = new StringWriter();
        var interpreter = new Interpreter(output, new StringReader("unused\n"));

        LanguageException error = Assert.Throws<LanguageException>(
            () => interpreter.Execute(Parse($"{name}(1);")));

        Assert.Contains("expects 0 argument", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new SourceSpan(1, 1), error.Span);
    }

    private static IReadOnlyList<Statement> Parse(string source) =>
        Parser.Parse(Lexer.Tokenize(source));

    private sealed class FlushTrackingWriter : StringWriter
    {
        public int FlushCount { get; private set; }

        public override void Flush()
        {
            FlushCount++;
            base.Flush();
        }
    }

    private sealed class FlushObservingReader : TextReader
    {
        private readonly StringReader inner;
        private readonly FlushTrackingWriter output;

        public FlushObservingReader(string value, FlushTrackingWriter output)
        {
            inner = new StringReader(value);
            this.output = output;
        }

        public List<int> FlushCounts { get; } = [];

        public override string? ReadLine()
        {
            FlushCounts.Add(output.FlushCount);
            return inner.ReadLine();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
