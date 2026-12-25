using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ArcticC.Tooling;

// Process one message at a time so requests see all preceding buffer updates.
// Only framed JSON goes to stdout. The caller owns all three streams.
internal sealed partial class LanguageServer(Stream output, TextWriter error)
{
    private const int MaxHeaderBytes = 8192;
    private const int MaxMessageBytes = 16 * 1024 * 1024;
    private bool initialized;
    private bool shutdown;

    internal static int Run(Stream input, Stream output, TextWriter error)
    {
        var server = new LanguageServer(output, error);
        var buffered = new BufferedStream(input);
        try
        {
            while (ReadFrame(buffered) is { } bytes)
            {
                JsonDocument message;
                try { message = JsonDocument.Parse(bytes); }
                catch (JsonException)
                {
                    server.Reject(null, -32700, "Parse error");
                    continue;
                }
                using (message)
                {
                    if (!server.Handle(message.RootElement))
                        return server.shutdown ? 0 : 1;
                }
            }
            return server.shutdown ? 0 : 1;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            error.WriteLine($"ArcticC language server: {exception.Message}");
            return 1;
        }
    }

    private static byte[]? ReadFrame(Stream input)
    {
        int length = -1;
        var line = new StringBuilder();
        for (int count = 0; count < MaxHeaderBytes; count++)
        {
            int value = input.ReadByte();
            if (value == -1 && count == 0)
                return null;
            if (value is < 0 or > 127)
                throw new InvalidDataException("Invalid or truncated LSP header.");
            if (value != '\n')
            {
                line.Append((char)value);
                continue;
            }

            string header = line.ToString().TrimEnd('\r');
            line.Clear();
            if (header.Length == 0)
            {
                if (length < 0)
                    throw new InvalidDataException("Missing Content-Length.");
                byte[] bytes = new byte[length];
                input.ReadExactly(bytes);
                return bytes;
            }
            int colon = header.IndexOf(':');
            if (colon < 1)
                throw new InvalidDataException("Malformed LSP header.");
            if (header[..colon].Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                (length >= 0 || !int.TryParse(header.AsSpan(colon + 1).Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out length) || length > MaxMessageBytes))
                throw new InvalidDataException("Invalid or oversized Content-Length.");
        }
        throw new InvalidDataException("LSP header is too long.");
    }

    private void Send(object message)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web);
        output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
        output.Write(body);
        output.Flush();
    }

    private void Reject(JsonElement? id, int code, string message) =>
        Send(new { jsonrpc = "2.0", id, error = new { code, message } });

    private bool Handle(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("jsonrpc", out var protocol) ||
            protocol.ValueKind != JsonValueKind.String || !protocol.ValueEquals("2.0") ||
            !message.TryGetProperty("method", out var name) || name.ValueKind != JsonValueKind.String ||
            (message.TryGetProperty("id", out var id) && id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)))
        {
            Reject(null, -32600, "Invalid Request");
            return true;
        }

        string method = name.GetString()!;
        bool request = id.ValueKind != JsonValueKind.Undefined;
        message.TryGetProperty("params", out var parameters);
        try
        {
            if (!request)
            {
                if (method == "exit")
                    return false;
                if (initialized && !shutdown)
                    Notify(method, parameters);
                return true;
            }

            if (shutdown || (initialized && method == "initialize"))
                Reject(id, -32600, "Invalid request for the current server state.");
            else if (!initialized && method != "initialize")
                Reject(id, -32002, "Server not initialized");
            else
            {
                object? result;
                switch (method)
                {
                    case "initialize":
                        initialized = true;
                        result = new
                        {
                            serverInfo = new { name = "ArcticC" },
                            capabilities = new
                            {
                                positionEncoding = "utf-16",
                                textDocumentSync = new { openClose = true, change = 2, save = true },
                                completionProvider = new { triggerCharacters = new[] { "." } },
                                signatureHelpProvider = new { triggerCharacters = new[] { "(", "," } },
                                definitionProvider = true,
                                hoverProvider = true,
                                documentFormattingProvider = true,
                            }
                        };
                        break;
                    case "shutdown":
                        shutdown = true;
                        result = null;
                        break;
                    case "textDocument/completion":
                    case "textDocument/signatureHelp":
                    case "textDocument/definition":
                    case "textDocument/hover":
                    case "textDocument/formatting":
                        result = Query(method, parameters);
                        break;
                    default:
                        Reject(id, -32601, "Method not found");
                        return true;
                }
                Send(new { jsonrpc = "2.0", id, result });
            }
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or EndOfStreamException))
        {
            // Invalid editor requests and transient project failures must not
            // terminate the session or produce responses to notifications.
            bool invalid = exception is ArgumentException or KeyNotFoundException or
                InvalidOperationException or FormatException or JsonException;
            if (request)
                Reject(id, invalid ? -32602 : -32603, invalid ? "Invalid params" : "Internal error");
            error.WriteLine($"{method}: {exception.Message}");
        }
        return true;
    }
}
