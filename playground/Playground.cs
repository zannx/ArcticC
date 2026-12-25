using System.IO.Compression;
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
    private const int ProjectLimit = SourceLimit * 8;
    private const int ItemLimit = 64;
    private const string Root = "/workspace/";
    private const string MainFile = "main.arcticc";
    private static readonly UTF8Encoding Utf8 = new(false, true);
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
    public static string Run(string source, string input) => RunCore(source, input, false);

    [JSExport]
    public static string RunProject(string json, string input) => RunCore(json, input, true);

    private static string RunCore(string source, string input, bool project)
    {
        if ((!project && source.Length > SourceLimit) || input.Length > SourceLimit)
            return Encode("", "Limit code and input to 32,768 characters each.");
        using var output = new LimitedWriter();
        using var reader = new StringReader(input);
        try
        {
            var program = project ? ExpandProject(ReadProject(source)) : Parser.Parse(Lexer.Tokenize(source));
            new Interpreter(output, reader, output, []).Execute(program);
            return Encode(output.ToString(), null);
        }
        catch (LanguageException problem)
        {
            return Encode(output.ToString(), problem.Message, problem.Span.Line, problem.Span.Column,
                project ? problem.Span.FilePath?.Replace(Root, "") : null);
        }
        catch (InvalidDataException problem)
        {
            return Encode("", problem.Message);
        }
        catch (OutputLimitException)
        {
            return Encode(output.ToString(), "Stopped after 65,536 characters of output.");
        }
    }

    private static IReadOnlyList<Statement> ExpandProject(Dictionary<string, string> files)
    {
        IReadOnlyList<Statement> Read(string path)
        {
            // ModuleLoader resolves relative imports before calling us. There
            // is no fallback to the runtime's filesystem or a network URL.
            if (!path.StartsWith(Root, StringComparison.Ordinal) ||
                !files.TryGetValue(path[Root.Length..], out var code))
                throw new IOException("File not found in this project.");
            var statements = Parser.Parse(Lexer.Tokenize(code, path));
            foreach (var import in statements.OfType<ImportStatement>())
            {
                int depth = path[Root.Length..].Count(c => c == '/');
                foreach (string part in import.Path.Split('/'))
                {
                    if (part == "..")
                    {
                        if (--depth < 0)
                            throw new LanguageException(import.Span, "Import goes outside this project.");
                    }
                    else if (part is not ("" or ".")) depth++;
                }
            }
            return statements;
        }
        return ModuleLoader.Expand(Read(Root + MainFile), Root + MainFile, readSourceModule: Read);
    }

    // Trailing "/" represents an empty folder. Archives only ever live in memory.
    private static Dictionary<string, string> ReadProject(string json)
    {
        var files = JsonSerializer.Deserialize(json, PlaygroundJson.Default.DictionaryStringString);
        if (files is null || files.Count > ItemLimit || !files.ContainsKey(MainFile))
            throw new InvalidDataException("A project needs main.arcticc and at most 64 entries.");
        int total = 0;
        foreach (var (name, code) in files)
        {
            if (code is null || code.Length > SourceLimit || (total += code.Length) > ProjectLimit)
                throw new InvalidDataException("Limit each file to 32,768 characters and the project to 262,144.");
            bool folder = name.EndsWith('/');
            if (name.Length > 180 || (folder ? code.Length != 0 : !name.EndsWith(".arcticc", StringComparison.Ordinal)) ||
                name.TrimEnd('/').Split('/').Any(s => s.Length is 0 or > 64 || s[0] == '.' || s[^1] == '.' ||
                    !s.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-')))
                throw new InvalidDataException("Use relative .arcticc file paths or folders.");
        }
        return files;
    }

    [JSExport]
    public static byte[] PackProject(string json)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var (path, code) in ReadProject(json))
            {
                var entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var output = entry.Open();
                output.Write(Utf8.GetBytes(code));
            }
        }
        return buffer.ToArray();
    }

    [JSExport]
    public static string UnpackProject(byte[] bytes)
    {
        if (bytes.Length > 1_048_576) throw new InvalidDataException("Project ZIP is too large.");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int total = 0;
        foreach (var entry in zip.Entries)
        {
            if (files.Count >= ItemLimit || entry.Length > SourceLimit * 3 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 || files.ContainsKey(entry.FullName))
                throw new InvalidDataException("Invalid entry in project ZIP.");
            using var input = entry.Open();
            var data = new byte[(int)entry.Length];
            input.ReadExactly(data);
            if (input.ReadByte() != -1) throw new InvalidDataException("Invalid ZIP size.");
            string value = Utf8.GetString(data).TrimStart('\uFEFF');
            if (value.Length > SourceLimit || (total += value.Length) > ProjectLimit)
                throw new InvalidDataException("Too much code in project ZIP.");
            files.Add(entry.FullName, value);
        }
        return JsonSerializer.Serialize(files, PlaygroundJson.Default.DictionaryStringString);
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

    private static string Encode(string output, string? error, int line = 0, int column = 0, string? file = null) =>
        JsonSerializer.Serialize(new Result(output, error, line, column, file), PlaygroundJson.Default.Result);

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

internal record Result(string Output, string? Error, int Line, int Column, string? File);

internal record FlightInput(int ms, bool left, bool right, bool reset);

[JsonSerializable(typeof(FlightInput))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Result))]
internal partial class PlaygroundJson : JsonSerializerContext { }
