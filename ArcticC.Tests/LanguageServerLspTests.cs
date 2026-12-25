using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ArcticC.Tooling;

namespace ArcticC.Tests;

public sealed class LanguageServerLspTests
{
    private const string UriText = "untitled:žiga";
    private static readonly JsonSerializerOptions Utf8 = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static object Request(object id, string method, object? parameters = null) =>
        new { jsonrpc = "2.0", id, method, @params = parameters };
    private static object Notify(string method, object? parameters = null) =>
        new { jsonrpc = "2.0", method, @params = parameters };
    private static object Open(string text, string uri = UriText) =>
        Notify("textDocument/didOpen", new { textDocument = new { uri, text, version = 1, languageId = "arcticc" } });
    private static object Query(int id, string command, int line, int character, string uri = UriText) =>
        Request(id, $"textDocument/{command}", new { textDocument = new { uri }, position = new { line, character } });
    private static object Close(string uri) => Notify("textDocument/didClose", new { textDocument = new { uri } });

    private static byte[] Frame(object message)
    {
        byte[] body = message is string raw ? Encoding.UTF8.GetBytes(raw) : JsonSerializer.SerializeToUtf8Bytes(message, Utf8);
        return [.. Encoding.ASCII.GetBytes($"Content-Type: application/vscode-jsonrpc; charset=utf-8\r\ncontent-length: {body.Length}\r\n\r\n"), .. body];
    }

    private static JsonElement[] Decode(byte[] response)
    {
        var messages = new List<JsonElement>();
        int offset = 0;
        while (offset < response.Length)
        {
            int headerLength = response.AsSpan(offset).IndexOf("\r\n\r\n"u8);
            Assert.True(headerLength > 0);
            string header = Encoding.ASCII.GetString(response, offset, headerLength);
            Assert.StartsWith("Content-Length: ", header);
            int length = int.Parse(header["Content-Length: ".Length..], System.Globalization.CultureInfo.InvariantCulture);
            offset += headerLength + 4;
            using var json = JsonDocument.Parse(response.AsMemory(offset, length));
            Assert.Equal("2.0", json.RootElement.GetProperty("jsonrpc").GetString());
            messages.Add(json.RootElement.Clone());
            offset += length;
        }
        return messages.ToArray();
    }

    private static JsonElement[] Run(params object[] messages)
    {
        using var input = new MemoryStream(messages.SelectMany(Frame).ToArray());
        using var output = new MemoryStream();
        using var errors = new StringWriter();
        Assert.Equal(0, LanguageServer.Run(input, output, errors));
        return Decode(output.ToArray());
    }

    private static JsonElement[] Session(params object[] messages) =>
        Run([Request("init", "initialize"), Notify("initialized"), .. messages, Request("stop", "shutdown"), Notify("exit")])[1..^1];

    [Fact]
    public void LspLifecyclePreservesRequestIdsAndRecoversFromInvalidJson()
    {
        var replies = Run(
            "{invalid", Request(2, "textDocument/hover"), Request("začetek", "initialize"),
            Notify("initialized"), Request(3, "initialize"), Notify("unknown"), Request(4, "unknown"),
            Request(5, "shutdown"), Request(6, "textDocument/definition"), Notify("exit"));

        Assert.Equal(7, replies.Length);
        Assert.Equal(-32700, replies[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(-32002, replies[1].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal("začetek", replies[2].GetProperty("id").GetString());
        var capabilities = replies[2].GetProperty("result").GetProperty("capabilities");
        Assert.Equal("utf-16", capabilities.GetProperty("positionEncoding").GetString());
        Assert.Equal(2, capabilities.GetProperty("textDocumentSync").GetProperty("change").GetInt32());
        Assert.Equal(-32600, replies[3].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(-32601, replies[4].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, replies[5].GetProperty("result").ValueKind);
        Assert.Equal(-32600, replies[6].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory]
    [InlineData("Content-Length: 4\r\n\r\n{}")]
    [InlineData("Content-Length: 2147483647\r\n\r\n")]
    [InlineData("Content-Length: 1\r\nContent-Length: 1\r\n\r\nx")]
    [InlineData("Content-Type: application/json\r\n\r\n")]
    public void LspRejectsInvalidOrTruncatedFrames(string frame)
    {
        using var input = new MemoryStream(Encoding.ASCII.GetBytes(frame));
        using var output = new MemoryStream();
        using var errors = new StringWriter();
        Assert.Equal(1, LanguageServer.Run(input, output, errors));
        Assert.NotEmpty(errors.ToString());
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void LspTracksUtf16IncrementalEditsAndClearsDiagnosticsOnClose()
    {
        object Change(int version, params object[] changes) =>
            Notify("textDocument/didChange", new { textDocument = new { uri = UriText, version }, contentChanges = changes });
        object Edit(int start, int end, string text) => new
        {
            range = new { start = new { line = 1, character = start }, end = new { line = 1, character = end } },
            text
        };
        const string prefix = "print(\"👋\"); ";
        var replies = Session(
            Open("local števec: number = 1;\r\n" + prefix + "števec = ;"),
            Change(2, Edit(prefix.Length, prefix.Length, "  "), Edit(prefix.Length + 11, prefix.Length + 11, "42")),
            Change(1, new { text = "stale" }),
            Change(3, new { text = "local x: number = \"bad\";" }),
            Close(UriText));

        Assert.Equal(4, replies.Length);
        var first = replies[0].GetProperty("params");
        Assert.Equal("textDocument/publishDiagnostics", replies[0].GetProperty("method").GetString());
        Assert.Equal(UriText, first.GetProperty("uri").GetString());
        var start = first.GetProperty("diagnostics")[0].GetProperty("range").GetProperty("start");
        Assert.Equal(1, start.GetProperty("line").GetInt32());
        Assert.Equal(prefix.Length + 9, start.GetProperty("character").GetInt32());
        Assert.Equal(0, replies[1].GetProperty("params").GetProperty("diagnostics").GetArrayLength());
        Assert.Equal(3, replies[2].GetProperty("params").GetProperty("version").GetInt32());
        Assert.Contains("number", replies[2].GetProperty("params").GetProperty("diagnostics")[0].GetProperty("message").GetString());
        Assert.Equal(0, replies[3].GetProperty("params").GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public void LspProvidesTypedSymbolsSignaturesAndFormattingForUnsavedSource()
    {
        const string source = "func seštej(a: number, b: number = 2): number { return a + b; }\r\nprint(\"👋\", seštej(1, 2));";
        const string signature = "seštej(a: number, b: number = 2): number";
        var replies = Session(Open(source), Query(1, "completion", 1, 15), Query(2, "definition", 1, 15),
            Query(3, "hover", 1, 15), Query(4, "signatureHelp", 1, 22), Query(5, "formatting", 0, 0));

        var completion = replies[1].GetProperty("result")[0];
        Assert.Equal("seštej", completion.GetProperty("label").GetString());
        var edit = completion.GetProperty("textEdit").GetProperty("range");
        Assert.Equal(12, edit.GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal(18, edit.GetProperty("end").GetProperty("character").GetInt32());
        var definition = replies[2].GetProperty("result");
        Assert.Equal(UriText, definition.GetProperty("uri").GetString());
        Assert.Equal(5, definition.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal("func " + signature, replies[3].GetProperty("result").GetProperty("contents").GetProperty("value").GetString());
        var help = replies[4].GetProperty("result");
        Assert.Equal(1, help.GetProperty("activeParameter").GetInt32());
        Assert.Equal(signature, help.GetProperty("signatures")[0].GetProperty("label").GetString());
        Assert.Equal(SourceFormatter.Format(source, UriText), replies[5].GetProperty("result")[0].GetProperty("newText").GetString());
    }

    [Fact]
    public void LspKeepsTheLastCompleteDocumentAfterInvalidEditsAndRequests()
    {
        var invalid = new { line = 50, character = 0 };
        var replies = Session(Open("func f(a) { return a; }\nf(1);"),
            Notify("textDocument/didChange", new
            {
                textDocument = new { uri = UriText, version = 2 },
                contentChanges = new object[]
                {
                    new { text = "discarded" },
                    new { text = "invalid", range = new { start = invalid, end = invalid } }
                }
            }),
            Query(1, "hover", 42, 0), Query(2, "definition", 1, 0));
        Assert.Equal(3, replies.Length);
        Assert.Equal(-32602, replies[1].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(UriText, replies[2].GetProperty("result").GetProperty("uri").GetString());
    }

    [Fact]
    public void LspFindsTheNamedArgumentAfterNestedCallsAndArrayLiterals()
    {
        const string prefix = "example(a: [1, other(2, 3)], c: ";
        const string declaration = "func example(a, b = 0, c = 1) { return c; }\n";
        var replies = Session(Open(declaration + prefix), Query(1, "signatureHelp", 1, prefix.Length),
            Query(2, "formatting", 0, 0));
        Assert.Equal(2, replies[1].GetProperty("result").GetProperty("activeParameter").GetInt32());
        Assert.Equal(0, replies[2].GetProperty("result").GetArrayLength());
    }

    [Fact]
    public void LspPrefersUnsavedImportsAndRechecksDependentsOnClose()
    {
        using var scratch = new TempModule();
        string library = new Uri(scratch.Path).AbsoluteUri;
        string entry = new Uri(Path.ChangeExtension(scratch.Path, "main.arcticc")).AbsoluteUri;
        var replies = Session(
            Open("func privateMember() { return 0; }\nexport func sum(a, b) { return a + b; }", library),
            Open("import \"lib.arcticc\" as lib;\nlib.sum(1, 2);", entry),
            Query(1, "completion", 1, 4, entry), Query(2, "definition", 1, 5, entry),
            Query(3, "signatureHelp", 1, 11, entry), Close(library));
        Assert.Equal(0, replies[1].GetProperty("params").GetProperty("diagnostics").GetArrayLength());
        var members = replies[2].GetProperty("result");
        Assert.Equal(1, members.GetArrayLength());
        Assert.Equal("sum", members[0].GetProperty("label").GetString());
        var location = replies[3].GetProperty("result");
        Assert.Equal(library, location.GetProperty("uri").GetString());
        Assert.Equal(1, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(1, replies[4].GetProperty("result").GetProperty("activeParameter").GetInt32());
        Assert.Equal(entry, replies[^1].GetProperty("params").GetProperty("uri").GetString());
        Assert.Equal(1, replies[^1].GetProperty("params").GetProperty("diagnostics").GetArrayLength());
    }

    private sealed class TempModule : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc lsp-");
        public string Path => System.IO.Path.Combine(root.FullName, "lib.arcticc");
        public TempModule() => File.WriteAllText(Path, "export func other() { return 1; }");
        public void Dispose()
        {
            File.Delete(Path);
            root.Delete();
        }
    }

    [Fact]
    public async Task LspCommandUsesTheBinaryStreamsOverRealPipes()
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { typeof(Program).Assembly.Location, "lsp" }
        };
        using var process = Process.Start(info)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using var output = new MemoryStream();
            Task copy = process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
            foreach (var message in new[] { Request("č", "initialize"), Open("print(\"ž\");"), Request(2, "shutdown"), Notify("exit") })
                await process.StandardInput.BaseStream.WriteAsync(Frame(message), timeout.Token);
            await process.StandardInput.BaseStream.FlushAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await copy;
            Assert.Empty(await errors);
            Assert.Equal(0, process.ExitCode);
            var replies = Decode(output.ToArray());
            Assert.Equal(3, replies.Length);
            Assert.Equal("č", replies[0].GetProperty("id").GetString());
            Assert.Equal("textDocument/publishDiagnostics", replies[1].GetProperty("method").GetString());
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }
}
