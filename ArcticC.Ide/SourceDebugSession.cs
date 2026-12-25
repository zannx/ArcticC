using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ArcticC.Tooling;

namespace ArcticC.Ide;

// One reader and one outstanding request at a time. The adapter acknowledges
// execution commands before it resumes the interpreter. ReadLine is a separate
// stop so a user never has to type into the protocol stream directly.
internal sealed class SourceDebugSession : IAsyncDisposable
{
    internal abstract record Stop;
    internal sealed record Input : Stop;
    internal sealed record Exit(int Code) : Stop;
    internal sealed record Variable(string Name, string Value, string Type);
    internal sealed record Pause(string Path, int Line, string Stack, List<Variable> Variables) : Stop;

    private readonly Process worker;
    private readonly BufferedStream reader;
    private readonly Action<string> output;
    private readonly CancellationToken cancellation;
    private readonly CancellationTokenRegistration registration;
    private int sequence;

    internal SourceDebugSession(Action<string> output, CancellationToken token)
    {
        this.output = output;
        cancellation = token;
        string host = Environment.ProcessPath ?? throw new IOException("Ni mogoče najti programa ArcticC IDE.");
        var start = new ProcessStartInfo(host)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = Encoding.UTF8
        };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(SourceDebugSession).Assembly.Location);
        start.ArgumentList.Add("--editor-debug-worker");
        worker = Process.Start(start) ?? throw new IOException("Razhroščevalnika ni mogoče zagnati.");
        reader = new BufferedStream(worker.StandardOutput.BaseStream);
        worker.ErrorDataReceived += (_, e) => { if (e.Data is { } line) output(line + Environment.NewLine); };
        worker.BeginErrorReadLine();
        registration = token.Register(StopWorker);
    }

    internal Task LaunchAsync(string program, string cwd, IReadOnlyList<string> args) => Task.Run(() =>
    {
        Request("initialize", new { adapterID = "arcticc" });
        Request("launch", new { program, cwd, args });
        if (Receive().GetProperty("event").GetString() != "initialized")
            throw new InvalidDataException("Razhroščevalnik ni pripravljen.");
    }, cancellation);

    internal Task<int[]> SetBreakpointsAsync(string path, int[] lines) => Task.Run(() =>
    {
        var result = Request("setBreakpoints", new { source = new { path }, breakpoints = lines.Select(line => new { line }) });
        return result.GetProperty("breakpoints").EnumerateArray()
            .Where(item => !item.GetProperty("verified").GetBoolean())
            .Select(item => item.GetProperty("line").GetInt32()).ToArray();
    }, cancellation);

    internal Task<Stop> ResumeAsync(string command, string? input = null) => Task.Run<Stop>(() =>
    {
        Request(command, input is null ? new { threadId = 1 } : new { context = "repl", expression = input });
        while (true)
        {
            var message = Receive();
            var body = message.GetProperty("body");
            switch (message.GetProperty("event").GetString())
            {
                case "output":
                    return new Input();
                case "stopped":
                    return Inspect();
                case "exited":
                    return new Exit(body.GetProperty("exitCode").GetInt32());
                case "terminated":
                    throw new IOException("Razhroščevalnik se je nepričakovano zaprl.");
            }
        }
    }, cancellation);

    private Pause Inspect()
    {
        var result = Request("stackTrace", new { threadId = 1, levels = 128 });
        var stack = result.GetProperty("stackFrames");
        var first = stack[0];
        var trace = new StringBuilder();
        foreach (var frame in stack.EnumerateArray())
            trace.AppendLine($"{frame.GetProperty("name")} · {frame.GetProperty("source").GetProperty("name")}:{frame.GetProperty("line")}");
        if (result.GetProperty("totalFrames").GetInt32() > stack.GetArrayLength())
            trace.AppendLine("…");

        var scopes = Request("scopes", new { frameId = first.GetProperty("id").GetInt32() });
        var values = new List<Variable>();
        foreach (var scope in scopes.GetProperty("scopes").EnumerateArray())
        {
            int variablesReference = scope.GetProperty("variablesReference").GetInt32();
            var items = Request("variables", new { variablesReference, count = 257 }).GetProperty("variables");
            string prefix = scope.GetProperty("name").GetString() == "Globals" ? "global · " : "";
            foreach (var item in items.EnumerateArray().Take(256))
                values.Add(new(prefix + item.GetProperty("name").GetString(),
                    item.GetProperty("value").GetString()!, item.GetProperty("type").GetString()!));
            if (items.GetArrayLength() > 256)
                values.Add(new(prefix + "…", "Prvih 256 vrednosti", ""));
        }
        return new Pause(first.GetProperty("source").GetProperty("path").GetString()!,
            first.GetProperty("line").GetInt32(), trace.ToString(), values);
    }

    private JsonElement Request(string command, object arguments)
    {
        cancellation.ThrowIfCancellationRequested();
        EditorMessage.Write(worker.StandardInput.BaseStream, new { seq = ++sequence, type = "request", command, arguments });
        var response = Receive();
        if (response.GetProperty("type").GetString() != "response" || response.GetProperty("request_seq").GetInt32() != sequence)
            throw new InvalidDataException("Nepričakovan odgovor razhroščevalnika.");
        if (!response.GetProperty("success").GetBoolean())
            throw new InvalidOperationException(response.GetProperty("message").GetString());
        return response.GetProperty("body");
    }

    private JsonElement Receive()
    {
        // Worker tasks may emit stdout/stderr even while the main thread is
        // paused. The bundled adapter reserves console events for readLine.
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = EditorMessage.Read(reader) ?? throw new EndOfStreamException("Prekinjena povezava z razhroščevalnikom.");
            var message = JsonSerializer.Deserialize<JsonElement>(frame);
            if (!message.TryGetProperty("event", out var name) || !name.ValueEquals("output"))
                return message;
            var body = message.GetProperty("body");
            if (body.GetProperty("category").ValueEquals("console"))
                return message;
            output(body.GetProperty("output").GetString()!);
        }
    }

    private void StopWorker()
    {
        try { if (!worker.HasExited) worker.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        await registration.DisposeAsync();
        try
        {
            worker.StandardInput.Close();
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException) { StopWorker(); }
        finally
        {
            reader.Dispose();
            worker.Dispose();
        }
    }
}
