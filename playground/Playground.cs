using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArcticC.Runtime;
using ArcticC.Compiler;
using ArcticC.Tooling;
using ArcticC.Syntax;

[assembly: SupportedOSPlatform("browser")]

public static partial class Playground
{
    private const int SourceLimit = ExportCommand.SourceLimit;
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

    [JSExport]
    public static byte[] Export(string source, byte[] kit)
    {
        if (source.Length > SourceLimit) throw new InvalidDataException("Source is too long.");
        return kit.Length == 0 ? WasmCompiler.Compile(Parser.Parse(Lexer.Tokenize(source))) :
            ExportCommand.Browser(source, kit);
    }

    // Each dedicated browser worker keeps its own interpreter scope. Reuse the
    // SDK simulation directly, without running its filesystem and HTTP host.
    private static class FrostRelay
    {
        internal static readonly Interpreter.VisualSession Session;
        internal static readonly FunctionStatement Handler;

        static FrostRelay()
        {
            using var source = new StreamReader(typeof(Playground).Assembly
                .GetManifestResourceStream("FrostRelay.simulation")!);
            var program = Parser.Parse(Lexer.Tokenize("""
                import "std:json" as json;

                """ + source.ReadToEnd() + """

                flight = start();
                func browserTick(raw) {
                    local input = json.parse(raw);
                    if (input["reset"]) { flight = start(); }
                    return json.stringify(update(flight, input["left"], input["right"], input["ms"]));
                }
                """));
            Handler = program.OfType<FunctionStatement>().Single(f => f.Name == "browserTick");
            Session = new Interpreter.VisualSession(program, "/simulation.arcticc", CancellationToken.None);
        }
    }

    [JSExport]
    public static string StepFlight(int ms, bool left, bool right, bool reset)
    {
        string input = JsonSerializer.Serialize(new FlightInput(Math.Clamp(ms, 0, 100), left, right, reset),
            PlaygroundJson.Default.FlightInput);
        return FrostRelay.Session.InvokeText(FrostRelay.Handler, input, CancellationToken.None)!;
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

internal record FlightInput(int ms, bool left, bool right, bool reset);

[JsonSerializable(typeof(FlightInput))]
[JsonSerializable(typeof(Result))]
internal partial class PlaygroundJson : JsonSerializerContext { }
