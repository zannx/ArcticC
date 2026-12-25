using System.Text;
using System.Text.Json;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

// One process per session. The reader stays available for pause, disconnect and
// breakpoint updates while the interpreter runs on a separate thread. The same
// lock protects the suspension point and serializes complete protocol messages.
internal sealed partial class DebugAdapter(Stream output) : IInterpreterDebugger
{
    private enum State { New, Ready, Configuring, Running, Paused, Ended }
    private readonly object gate = new();
    private readonly CancellationTokenSource cancellation = new();
    private State state;
    private int sequence;
    private int lineOffset, columnOffset;
    private bool noDebug;
    private bool? stopOnEntry;
    private string? pendingStop;
    private int stepDepth = -1;
    private Interpreter.DebugProgram? program;
    private string[] arguments = [];

    internal static int Run(Stream input, Stream output, TextWriter error)
    {
        var adapter = new DebugAdapter(output);
        var buffered = new BufferedStream(input);
        try
        {
            while (EditorMessage.Read(buffered) is { } bytes)
            {
                using var message = JsonDocument.Parse(bytes);
                lock (adapter.gate)
                {
                    if (!adapter.Handle(message.RootElement))
                        break;
                }
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            error.WriteLine($"ArcticC debug adapter: {ex.Message}");
            return 1;
        }
        finally
        {
            lock (adapter.gate)
                adapter.Cancel(notify: false);
        }
    }

    private void Event(string name, object? body = null)
    {
        lock (gate)
            EditorMessage.Write(output, new { seq = ++sequence, type = "event", @event = name, body = body ?? new { } });
    }

    private static JsonElement Property(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;

    private static string Text(JsonElement obj, string name) =>
        Property(obj, name).GetString() ?? throw new ArgumentException($"Missing {name}.");

    private static int Number(JsonElement obj, string name, int fallback = 0) =>
        Property(obj, name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : fallback;

    private bool Handle(JsonElement message)
    {
        if (Property(message, "type") is not { ValueKind: JsonValueKind.String } type || !type.ValueEquals("request") ||
            Property(message, "seq") is not { ValueKind: JsonValueKind.Number } id || !id.TryGetInt32(out int request) ||
            Property(message, "command") is not { ValueKind: JsonValueKind.String } name)
            throw new InvalidDataException("Expected a debug request.");

        string command = name.GetString()!;
        JsonElement args = Property(message, "arguments");
        void Reply(object? body = null) => EditorMessage.Write(output,
            new { seq = ++sequence, type = "response", request_seq = request, command, success = true, body = body ?? new { } });

        try
        {
            switch (command)
            {
                case "initialize" when state == State.New:
                    lineOffset = Property(args, "linesStartAt1").ValueKind == JsonValueKind.False ? 1 : 0;
                    columnOffset = Property(args, "columnsStartAt1").ValueKind == JsonValueKind.False ? 1 : 0;
                    state = State.Ready;
                    Reply(new
                    {
                        supportsConfigurationDoneRequest = true,
                        supportsEvaluateForHovers = true,
                        supportsTerminateRequest = true
                    });
                    break;
                case "launch" when state == State.Ready:
                    Launch(args);
                    state = State.Configuring;
                    Reply();
                    Event("initialized");
                    break;
                // VS Code can clear breakpoints while closing a terminated session.
                case "setBreakpoints" when program is not null:
                    Reply(SetBreakpoints(args));
                    break;
                case "setExceptionBreakpoints":
                    Reply();
                    break;
                case "configurationDone" when state == State.Configuring:
                    if (stopOnEntry ?? !breakpoints.Values.Any(lines => lines.Count > 0))
                        pendingStop = "entry";
                    state = State.Running;
                    Reply();
                    _ = Task.Run(Execute);
                    break;
                case "threads":
                    Reply(new { threads = new[] { new { id = 1, name = "ArcticC" } } });
                    break;
                case "stackTrace" when state == State.Paused:
                    Reply(StackTrace(args));
                    break;
                case "scopes" when state == State.Paused:
                    Reply(Scopes(Frame(args)));
                    break;
                case "variables" when state == State.Paused:
                    Reply(Variables(args));
                    break;
                case "evaluate" when state == State.Paused:
                    Reply(Evaluate(args));
                    break;
                case "evaluate" when state == State.Running && waitingForInput && Property(args, "context").GetString() == "repl":
                    inputLine = Text(args, "expression");
                    waitingForInput = false;
                    Reply(new { result = "", variablesReference = 0 });
                    Monitor.PulseAll(gate);
                    break;
                case "pause" when state == State.Running && !noDebug:
                    if (waitingForInput)
                        throw new InvalidOperationException("The program is waiting for input in the Debug Console.");
                    pendingStop = "pause";
                    Reply();
                    break;
                case "continue" or "next" or "stepIn" or "stepOut" when state == State.Paused:
                    stepDepth = command switch
                    {
                        "next" => stoppedDepth,
                        "stepIn" => int.MaxValue,
                        "stepOut" => stoppedDepth - 1,
                        _ => -1
                    };
                    frames = [];
                    references.Clear();
                    state = State.Running;
                    Reply(command == "continue" ? new { allThreadsContinued = true } : null);
                    Monitor.PulseAll(gate);
                    break;
                case "terminate":
                    Reply();
                    Cancel(notify: true);
                    break;
                case "disconnect":
                    Reply();
                    return false;
                default:
                    throw new InvalidOperationException($"Cannot {command} in the current ArcticC debug session.");
            }
        }
        catch (Exception ex) when (ex is LanguageException or ArgumentException or IOException or
            UnauthorizedAccessException or InvalidOperationException or FormatException or NotSupportedException)
        {
            string reason = ex is LanguageException e ? Diagnostic(e) : ex.Message;
            EditorMessage.Write(output, new
            {
                seq = ++sequence, type = "response", request_seq = request, command, success = false, message = reason
            });
        }
        return true;
    }

    private void Launch(JsonElement args)
    {
        string path = Text(args, "program");
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Choose an absolute ArcticC program path.");
        path = Path.GetFullPath(path);
        string cwd = Property(args, "cwd").ValueKind == JsonValueKind.String
            ? Text(args, "cwd") : Path.GetDirectoryName(path)!;
        if (!Path.IsPathFullyQualified(cwd))
            throw new ArgumentException("Choose an absolute working directory.");
        Directory.SetCurrentDirectory(cwd);
        var values = Property(args, "args");
        arguments = values.ValueKind == JsonValueKind.Undefined ? [] : values.EnumerateArray()
            .Select(v => v.GetString() ?? throw new ArgumentException("Invalid argument.")).ToArray();
        noDebug = Property(args, "noDebug").ValueKind == JsonValueKind.True;
        var entry = Property(args, "stopOnEntry");
        stopOnEntry = entry.ValueKind == JsonValueKind.Undefined ? null : entry.GetBoolean();

        // Verify breakpoints against the exact program that will run, including imports.
        var statements = Parser.Parse(Lexer.Tokenize(File.ReadAllText(path), path));
        program = new Interpreter.DebugProgram(statements, path, noDebug ? null : this);
        foreach (SourceSpan span in program.Locations)
        {
            if (!locations.TryGetValue(span.FilePath!, out var lines))
                locations.Add(span.FilePath!, lines = []);
            lines.Add(span.Line);
        }
    }

    private static string Diagnostic(LanguageException ex) =>
        $"{ex.Span.FilePath}({ex.Span.Line},{ex.Span.Column}): {ex.Message}";

    private void Execute()
    {
        int exitCode = 0;
        var stdout = new ConsoleWriter(this, "stdout");
        var stderr = new ConsoleWriter(this, "stderr");
        try
        {
            program!.Execute(new Interpreter(stdout, new ConsoleReader(this), stderr, arguments, cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            stderr.WriteLine(ex is LanguageException e ? Diagnostic(e) : ex.Message);
            exitCode = 1;
        }
        lock (gate)
        {
            if (state == State.Ended) return;
            state = State.Ended;
            Event("exited", new { exitCode });
            Event("terminated");
        }
    }

    private void Cancel(bool notify)
    {
        waitingForInput = false;
        cancellation.Cancel();
        Monitor.PulseAll(gate);
        bool active = state is State.Running or State.Paused or State.Configuring;
        state = State.Ended;
        if (notify && active) Event("terminated");
    }

    // stdin/stdout are reserved for framed messages. Program I/O goes through
    // Debug Console events and a REPL response only while readLine is waiting.
    private string? inputLine;
    private bool waitingForInput;

    private sealed class ConsoleReader(DebugAdapter session) : TextReader
    {
        public override string? ReadLine()
        {
            lock (session.gate)
            {
                session.waitingForInput = true;
                session.Event("output", new { category = "console", output = "Enter a line in the Debug Console.\n" });
                while (session.waitingForInput && !session.cancellation.IsCancellationRequested)
                    Monitor.Wait(session.gate);
                session.cancellation.Token.ThrowIfCancellationRequested();
                return session.inputLine;
            }
        }
    }

    private sealed class ConsoleWriter(DebugAdapter session, string category) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) => Write(value.ToString());
        public override void Write(string? value)
        {
            if (!string.IsNullOrEmpty(value))
                session.Event("output", new { category, output = value });
        }
    }
}
