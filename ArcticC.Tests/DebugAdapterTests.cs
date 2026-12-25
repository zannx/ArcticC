using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ArcticC.Tests;

public sealed class DebugAdapterTests
{
    private static readonly object Thread = new { threadId = 1 };

    [Fact]
    public async Task StepsThroughImportedCodeAndInspectsThePausedStack()
    {
        await using var dap = new Adapter("""
            import "račun.arcticc" as m;
            n = 2;

            n = m.zvišaj(n);
            n = m.zvišaj(n);
            izpiši(args()[0], n);
            """);
        string module = dap.Write("račun.arcticc", """
            export func zvišaj(x) {
                pair = [x, x + 1];
                return pair[1];
            }
            """);
        await dap.Launch();
        var points = await dap.Breakpoints(3, 4);
        Assert.False(points[0].GetProperty("verified").GetBoolean());
        Assert.True(points[1].GetProperty("verified").GetBoolean());
        await dap.Request("configurationDone");
        await dap.Stop("breakpoint", dap.Entry, 4);
        var threads = await dap.Request("threads");
        Assert.Equal(1, Assert.Single(threads.GetProperty("threads").EnumerateArray()).GetProperty("id").GetInt32());

        await dap.Request("stepIn", Thread);
        var stack = await dap.Stop("step", module, 2);
        Assert.Equal(2, stack.GetArrayLength());
        Assert.Contains("zvišaj", stack[0].GetProperty("name").GetString());
        Assert.Equal(4, stack[1].GetProperty("line").GetInt32());
        Assert.Equal(dap.Entry, stack[1].GetProperty("source").GetProperty("path").GetString());
        var argument = Assert.Single((await dap.Locals(stack[0])).EnumerateArray());
        Assert.Equal("x", argument.GetProperty("name").GetString());
        Assert.Equal("2", argument.GetProperty("value").GetString());

        await dap.Request("next", Thread);
        stack = await dap.Stop("step", module, 3);
        var pair = (await dap.Locals(stack[0])).EnumerateArray().Single(v => v.GetProperty("name").ValueEquals("pair"));
        var items = await dap.Variables(pair);
        Assert.Equal(new[] { "2", "3" }, items.EnumerateArray().Select(item => item.GetProperty("value").GetString()));
        Assert.Equal("2", await dap.Evaluate(stack[1], "n"));
        await dap.Request("stepOut", Thread);
        stack = await dap.Stop("step", dap.Entry, 5);
        Assert.Equal("3", await dap.Evaluate(stack[0], "n"));
        await dap.Request("next", Thread);
        stack = await dap.Stop("step", dap.Entry, 6);
        Assert.Equal("4", await dap.Evaluate(stack[0], "n"));
        await dap.Finish("Živjo,4");
    }

    [Fact]
    public async Task CanAddAndRemoveBreakpointsDuringALoop()
    {
        await using var dap = new Adapter("""
            i = 0;
            while (i < 3) {
                i = i + 1;
            }
            print(i);
            """);
        await dap.Launch(stopOnEntry: true);
        await dap.Request("configurationDone");
        await dap.Stop("entry", dap.Entry, 1);
        await dap.Breakpoints(3);
        foreach (string expected in new[] { "0", "1" })
        {
            await dap.Request("continue", Thread);
            var stack = await dap.Stop("breakpoint", dap.Entry, 3);
            Assert.Equal(expected, await dap.Evaluate(stack[0], "i"));
        }
        Assert.Empty((await dap.Breakpoints()).EnumerateArray());
        await dap.Finish("3");
    }

    [Fact]
    public async Task CanPauseAnEmptyInfiniteLoopAndDisconnectWhileStopped()
    {
        await using var dap = new Adapter("for (;;) {}");
        await dap.Launch();
        await dap.Request("configurationDone");
        await dap.Request("pause", Thread);
        await dap.Stop("pause", dap.Entry, 1);
        await dap.Disconnect();
    }

    [Fact]
    public async Task StopsByDefaultWithoutBreakpointsAndInvalidatesOldReferences()
    {
        await using var dap = new Adapter("n = 1;\nprint(n);");
        await dap.Initialize();
        await dap.Request("launch", new { program = dap.Entry });
        await dap.Event("initialized");
        await dap.Request("configurationDone");
        var frames = await dap.Stop("entry", dap.Entry, 1);
        int frameId = frames[0].GetProperty("id").GetInt32();
        var scopes = await dap.Request("scopes", new { frameId });
        int variablesReference = scopes.GetProperty("scopes")[0].GetProperty("variablesReference").GetInt32();
        await dap.Request("next", Thread);
        await dap.Stop("step", dap.Entry, 2);
        await dap.Request("scopes", new { frameId }, success: false);
        await dap.Request("variables", new { variablesReference }, success: false);
        await dap.Finish("1");
    }

    [Fact]
    public async Task DebugConsoleInputIsSeparateFromProtocolMessages()
    {
        await using var dap = new Adapter("name = readLine();\nprint(name);");
        await dap.Launch();
        await dap.Breakpoints(2);
        await dap.Request("configurationDone");
        var prompt = await dap.Event("output");
        Assert.Equal("console", prompt.GetProperty("category").GetString());
        await dap.Request("evaluate", new { expression = "ignored", context = "watch" }, success: false);
        await dap.Request("evaluate", new { expression = "Živjo!", context = "repl" });
        await dap.Stop("breakpoint", dap.Entry, 2);
        await dap.Finish("Živjo!");
    }

    [Fact]
    public async Task StopCancelsPausedProgramWithoutResumingIt()
    {
        await using var dap = new Adapter("for (;;) {}");
        await dap.Launch(stopOnEntry: true);
        await dap.Request("configurationDone");
        await dap.Stop("entry", dap.Entry, 1);
        await dap.Request("terminate");
        await dap.Event("terminated");
        await dap.Disconnect();
    }

    [Fact]
    public async Task InvalidProgramFailsLaunchAndStillAcceptsDisconnect()
    {
        await using var dap = new Adapter("n = ;");
        await dap.Initialize();
        var failure = await dap.Request("launch", new { program = dap.Entry }, success: false);
        Assert.False(string.IsNullOrWhiteSpace(failure.GetProperty("message").GetString()));
        await dap.Disconnect();
    }

    // Talk to the shipped entry point over pipes. UTF-8 paths, identifiers and
    // arguments exercise byte framing in addition to the debugger state machine.
    private sealed class Adapter : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Utf8 = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc dap ");
        private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
        private readonly Process process;
        private readonly BufferedStream stream;
        private readonly Task<string> errors;
        private readonly StringBuilder stdout = new();
        private int sequence;
        public string Entry { get; }

        public Adapter(string program)
        {
            Entry = Write("začetek & test.arcticc", program);
            process = Process.Start(new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { typeof(Program).Assembly.Location, "dap" }
            })!;
            stream = new BufferedStream(process.StandardOutput.BaseStream);
            errors = process.StandardError.ReadToEndAsync(timeout.Token);
        }

        public string Write(string name, string text)
        {
            string path = Path.Combine(root.FullName, name);
            File.WriteAllText(path, text);
            return path;
        }

        public async Task Initialize()
        {
            var capabilities = await Request("initialize", new { adapterID = "arcticc", linesStartAt1 = true, columnsStartAt1 = true });
            Assert.True(capabilities.GetProperty("supportsConfigurationDoneRequest").GetBoolean());
        }

        public async Task Launch(bool stopOnEntry = false)
        {
            await Initialize();
            await Request("launch", new { program = Entry, cwd = root.FullName, args = new[] { "Živjo" }, stopOnEntry });
            await Event("initialized");
        }

        public async Task<JsonElement> Breakpoints(params int[] lines)
        {
            var result = await Request("setBreakpoints", new
            {
                source = new { path = Entry },
                breakpoints = lines.Select(line => new { line })
            });
            return result.GetProperty("breakpoints");
        }

        public async Task<JsonElement> Stop(string reason, string source, int line)
        {
            var stop = await Event("stopped");
            Assert.Equal(reason, stop.GetProperty("reason").GetString());
            Assert.Equal(1, stop.GetProperty("threadId").GetInt32());
            var stack = (await Request("stackTrace", Thread)).GetProperty("stackFrames");
            Assert.Equal(source, stack[0].GetProperty("source").GetProperty("path").GetString());
            Assert.Equal(line, stack[0].GetProperty("line").GetInt32());
            return stack;
        }

        public async Task<string?> Evaluate(JsonElement frame, string expression)
        {
            var body = await Request("evaluate", new { frameId = frame.GetProperty("id").GetInt32(), expression, context = "watch" });
            return body.GetProperty("result").GetString();
        }

        public async Task<JsonElement> Locals(JsonElement frame)
        {
            var body = await Request("scopes", new { frameId = frame.GetProperty("id").GetInt32() });
            var locals = body.GetProperty("scopes").EnumerateArray().Single(s => s.GetProperty("name").ValueEquals("Locals"));
            return await Variables(locals);
        }

        public async Task<JsonElement> Variables(JsonElement container)
        {
            var variablesReference = container.GetProperty("variablesReference").GetInt32();
            Assert.True(variablesReference > 0);
            return (await Request("variables", new { variablesReference })).GetProperty("variables");
        }

        public async Task Finish(string expected)
        {
            await Request("continue", Thread);
            var exit = await Event("exited");
            Assert.Equal(0, exit.GetProperty("exitCode").GetInt32());
            await Event("terminated");
            Assert.Equal(expected, stdout.ToString());
            await Disconnect();
        }

        public async Task Disconnect()
        {
            await Request("disconnect");
            await process.WaitForExitAsync(timeout.Token);
            Assert.Empty(await errors);
            Assert.Equal(0, process.ExitCode);
        }

        public async Task<JsonElement> Request(string command, object? arguments = null, bool success = true)
        {
            var message = new { seq = ++sequence, type = "request", command, arguments = arguments ?? new { } };
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, Utf8);
            var input = process.StandardInput.BaseStream;
            await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), timeout.Token);
            await input.WriteAsync(body, timeout.Token);
            await input.FlushAsync(timeout.Token);
            var response = await Read().WaitAsync(timeout.Token);
            Assert.Equal("response", response.GetProperty("type").GetString());
            Assert.Equal(sequence, response.GetProperty("request_seq").GetInt32());
            Assert.Equal(command, response.GetProperty("command").GetString());
            Assert.True(success == response.GetProperty("success").GetBoolean(), response.GetRawText());
            return success && response.TryGetProperty("body", out var result) ? result : response;
        }

        public async Task<JsonElement> Event(string name)
        {
            var message = await Read(includeOutput: name == "output").WaitAsync(timeout.Token);
            Assert.Equal("event", message.GetProperty("type").GetString());
            Assert.Equal(name, message.GetProperty("event").GetString());
            return message.TryGetProperty("body", out var body) ? body : default;
        }

        private async Task<JsonElement> Read(bool includeOutput = false)
        {
            byte[] header = new byte[128];
            while (true)
            {
                int count = 0;
                do
                {
                    await stream.ReadExactlyAsync(header.AsMemory(count++, 1), timeout.Token);
                } while (!header.AsSpan(0, count).EndsWith("\r\n\r\n"u8));
                string line = Encoding.ASCII.GetString(header, 0, count - 4);
                Assert.StartsWith("Content-Length: ", line);
                int length = int.Parse(line["Content-Length: ".Length..], CultureInfo.InvariantCulture);
                Assert.InRange(length, 1, 1024 * 1024);
                byte[] bytes = new byte[length];
                await stream.ReadExactlyAsync(bytes, timeout.Token);
                var message = JsonSerializer.Deserialize<JsonElement>(bytes);
                if (!message.TryGetProperty("event", out var name)) return message;
                switch (name.GetString())
                {
                    case "output":
                        if (includeOutput) return message;
                        var output = message.GetProperty("body");
                        if (output.GetProperty("category").ValueEquals("stdout"))
                            stdout.Append(output.GetProperty("output").GetString());
                        break;
                    case "continued" or "thread" or "process":
                        break;
                    default:
                        return message;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync();
            }
            await stream.DisposeAsync();
            process.Dispose();
            timeout.Dispose();
            root.Delete(recursive: true);
        }
    }
}
