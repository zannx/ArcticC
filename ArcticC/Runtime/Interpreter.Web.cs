using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    // Resolve only the declared endpoints, once, before accepting any requests.
    private sealed record Endpoint(string Method, string[] Segments, Function Handler);

    private object? ServeWeb(object?[] args, ExecutionState state, SourceSpan span)
    {
        StandardArity("http.serve", args, 2, span);
        int port = RequireNetworkInteger(args[0], "Port", 65535, span);
        if (state.Entry is not Scope entry || args[1] is not (ArrayValue or ListValue))
            throw new LanguageException(span, "Expected a list of routes in the main program.");
        var routes = new List<Endpoint>();
        var shapes = new HashSet<string>(StringComparer.Ordinal);
        foreach (object? item in StandardSequence(args[1]))
        {
            if (item is not ArrayValue { Values: [string method, string path, string name] } ||
                method is not ("GET" or "POST") || !path.StartsWith('/') || path.Contains('?') || path.Contains('#'))
                throw new LanguageException(span, "Expected web.route with GET or POST, a path and a handler name.");
            if (entry.FindCallable(name) is not Function handler || handler.Declaration.Parameters.Count != 1)
                throw new LanguageException(span, $"Expected a top-level function '{name}' with one request argument.");
            string[] segments = path.Split('/');
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string part in segments.Where(s => s.StartsWith(':')))
                if (part.Length == 1 || !names.Add(part[1..]) ||
                    part[1..].Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                    throw new LanguageException(span, $"Invalid or repeated parameter '{part}' in '{path}'.");
            string shape = string.Join('/', segments.Select(s => s.StartsWith(':') ? ":" : s));
            if (!shapes.Add(method + " " + shape))
                throw new LanguageException(span, $"Duplicate {method} route '{path}'.");
            routes.Add(new Endpoint(method, segments, handler));
        }
        if (routes.Count == 0)
            throw new LanguageException(span, "Register at least one route before starting the server.");

        // VisualHttp bounds headers, bodies, time and simultaneous clients, and validates Host.
        // Each request gets its own execution deadline. Only one handler mutates program state.
        using var serial = new SemaphoreSlim(1);
        async Task<VisualHttp.Response> Handle(VisualHttp.Request request, TextWriter _, CancellationToken token)
        {
            await serial.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return DispatchWeb(routes, entry, request, token);
            }
            catch (LanguageException e)
            {
                error.WriteLine($"Web handler: {e.Message}");
                return WebError(HttpStatusCode.InternalServerError, "Handler failed");
            }
            finally
            {
                serial.Release();
            }
        }

        // A handler shares the program scope, but not the entry thread's worker
        // lifetime. Joining a main-program job could pin the handler after timeout.
        // Also disallow a nested listener. Restore both on shutdown or bind failure.
        WorkerGroup? workers = state.Workers;
        state.Workers = null;
        state.Entry = null;
        try
        {
            VisualHttp.ListenAsync(IPAddress.Loopback, port, output, Handle, executionCancellation)
                .GetAwaiter().GetResult();
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            throw new LanguageException(span, $"Cannot serve local HTTP: {ex.Message}");
        }
        finally
        {
            state.Entry = entry;
            state.Workers = workers;
        }
    }

    private VisualHttp.Response DispatchWeb(List<Endpoint> routes, Scope entry, VisualHttp.Request request, CancellationToken token)
    {
        if (request.Origin is not null &&
            !string.Equals(request.Origin, "http://" + request.Host, StringComparison.OrdinalIgnoreCase))
            return WebError(HttpStatusCode.Forbidden, "Origin must match the local server");

        string[] parts = request.Route.Split('?', 2);
        var query = new DictionaryValue();
        string[] segments;
        try
        {
            if (request.Route.Contains('#'))
                throw new FormatException();
            segments = parts[0].Split('/').Select(DecodePart).ToArray();
            if (segments.Any(s => s.Contains('/') || s.Contains('\\')))
                throw new FormatException();
            if (parts.Length == 2 && parts[1] != "")
            {
                foreach (string pair in parts[1].Split('&'))
                {
                    string[] field = pair.Replace('+', ' ').Split('=', 2);
                    string key = DecodePart(field[0]);
                    if (key == "" || query.ContainsKey(key))
                        throw new FormatException();
                    query[key] = field.Length == 2 ? DecodePart(field[1]) : "";
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
        {
            return WebError(HttpStatusCode.BadRequest, "Invalid path or query");
        }

        string method = request.Method == "HEAD" ? "GET" : request.Method;
        bool get = false, post = false;
        foreach (Endpoint route in routes)
        {
            if (segments.Length != route.Segments.Length)
                continue;
            var parameters = new DictionaryValue();
            int i = 0;
            for (; i < segments.Length; i++)
            {
                string pattern = route.Segments[i];
                if (pattern.StartsWith(':') && segments[i] != "")
                    parameters[pattern[1..]] = segments[i];
                else if (pattern != segments[i])
                    break;
            }
            if (i != segments.Length)
                continue;
            get |= route.Method == "GET";
            post |= route.Method == "POST";
            if (route.Method != method)
                continue;

            object? body = null;
            if (method == "POST")
            {
                if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/json",
                        StringComparison.OrdinalIgnoreCase))
                    return WebError(HttpStatusCode.UnsupportedMediaType, "Expected application/json");
                try
                {
                    body = ParseStandardJson(NetworkUtf8.GetString(request.Body));
                }
                catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException
                    or DecoderFallbackException or EncoderFallbackException)
                {
                    return WebError(HttpStatusCode.BadRequest, "Invalid JSON");
                }
            }

            var data = new DictionaryValue
            {
                ["method"] = request.Method, ["path"] = parts[0], ["query"] = query,
                ["params"] = parameters, ["body"] = body,
            };
            var interpreter = new Interpreter(output, TextReader.Null, error, programArguments, token);
            var decl = route.Handler.Declaration;
            object? reply = interpreter.CallCallable(decl.Name, [new LiteralExpression(data, decl.Span)], [],
                decl.Span, route.Handler, entry, callDepth: 0, depth: 0);
            if (reply is not ArrayValue { Values: [decimal status, string media, string content] } ||
                status is not (200 or 201 or 400 or 403 or 404 or 409 or 500) ||
                media is not ("application/json" or "text/html" or "text/javascript" or "text/plain") ||
                NetworkUtf8.GetByteCount(content) > NetworkBodyLimit)
                throw new LanguageException(decl.Span, $"Invalid response from '{decl.Name}'.");
            return VisualHttp.Response.Text((HttpStatusCode)status, content, media, inspector: media == "text/html");
        }
        if (get || post)
            throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Method not allowed.",
                (get, post) switch { (true, true) => "GET, HEAD, POST", (true, false) => "GET, HEAD", _ => "POST" });
        return WebError(HttpStatusCode.NotFound, "Route not found");
    }

    private static VisualHttp.Response WebError(HttpStatusCode code, string message) =>
        VisualHttp.Response.Text(code, WriteStandardJson(new DictionaryValue { ["error"] = message }), "application/json");

    // The parser has already restricted the target to printable ASCII.
    private static string DecodePart(string value)
    {
        if (!value.Contains('%'))
            return value;
        byte[] bytes = new byte[value.Length];
        int length = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '%')
                bytes[length++] = (byte)value[i];
            else
            {
                if (i + 2 >= value.Length || !Uri.IsHexDigit(value[i + 1]) || !Uri.IsHexDigit(value[i + 2]))
                    throw new FormatException();
                bytes[length++] = (byte)((Uri.FromHex(value[i + 1]) << 4) + Uri.FromHex(value[i + 2]));
                i += 2;
            }
        }
        string decoded = NetworkUtf8.GetString(bytes, 0, length);
        return decoded.Any(char.IsControl) ? throw new FormatException() : decoded;
    }
}
