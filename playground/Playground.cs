using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArcticC.Runtime;
using ArcticC.Syntax;

[assembly: SupportedOSPlatform("browser")]

public static partial class Playground
{
    private const int SourceLimit = 32_768;
    public static void Main() { }

    [JSExport]
    public static string Highlight(string source)
    {
        if (source.Length > SourceLimit) return "";
        // UTF-16 offsets also index JavaScript strings. Only numbers cross this boundary.
        var data = new StringBuilder();
        foreach (var span in Lexer.Highlight(source))
            data.Append(span.Start).Append(',').Append(span.Length).Append(',').Append((int)span.Kind).Append(';');
        return data.ToString();
    }

    [JSExport]
    public static string Run(string source, string input)
    {
        if (source.Length > SourceLimit || input.Length > SourceLimit)
            return Encode("", "Limit code and input to 32,768 characters each.");
        using var output = new LimitedWriter();
        using var reader = new StringReader(input);
        try
        {
            var program = Parser.Parse(Lexer.Tokenize(source));
            new Interpreter(output, reader, output, []).Execute(program);
            return Encode(output.ToString(), null);
        }
        catch (LanguageException problem)
        {
            return Encode(output.ToString(), problem.Message, problem.Span.Line, problem.Span.Column);
        }
        catch (OutputLimitException)
        {
            return Encode(output.ToString(), "Stopped after 65,536 characters of output.");
        }
    }

    private static string Encode(string output, string? error, int line = 0, int column = 0) =>
        JsonSerializer.Serialize(new Result(output, error, line, column), PlaygroundJson.Default.Result);

    private sealed class OutputLimitException : Exception { }

    private sealed class LimitedWriter : StringWriter
    {
        public override void Write(string? value)
        {
            int remaining = 65_536 - GetStringBuilder().Length;
            if (value != null && value.Length > remaining)
            {
                base.Write(value[..remaining]);
                throw new OutputLimitException();
            }
            base.Write(value);
        }
    }
}

internal record Result(string Output, string? Error, int Line, int Column);

[JsonSerializable(typeof(Result))]
internal partial class PlaygroundJson : JsonSerializerContext { }
