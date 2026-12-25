using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ArcticC.Projects;

internal static class VisualHttp
{
    private const int HeaderLimit = 16 * 1024;
    private const int FormLimit = 16 * 1024;
    private const int ConcurrentConnections = 8;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal sealed record Request(string Method, string Route, string Host, string? ContentType, byte[] Body)
    {
        internal string? Origin { get; init; }
    }

    internal sealed record Response(HttpStatusCode Status, string ContentType, ReadOnlyMemory<byte> Body, bool PixelPreview = false,
        bool HostedScript = false, bool Inspector = false)
    {
        internal static Response Text(HttpStatusCode status, string content, string mediaType = "text/plain", bool pixelPreview = false,
            bool hostedScript = false, bool inspector = false) =>
            new(status, mediaType + "; charset=utf-8", Encoding.UTF8.GetBytes(content), pixelPreview, hostedScript, inspector);
    }

    internal sealed class RequestException(HttpStatusCode status, string message, string? allowedMethods = null) : Exception(message)
    {
        internal HttpStatusCode Status { get; } = status;
        internal string? AllowedMethods { get; } = allowedMethods;
    }

    internal static IPAddress ParseAddress(string address)
    {
        if (string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase))
            return IPAddress.Loopback;
        if (IPAddress.TryParse(address, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetwork)
            return ip;
        throw new ArgumentException("The visual host listens on localhost or an IPv4 address.", nameof(address));
    }

    internal static async Task ListenAsync(IPAddress binding, int port, TextWriter output,
        Func<Request, TextWriter, CancellationToken, Task<Response>> serve, CancellationToken token, Action<Uri>? onReady = null)
    {
        token.ThrowIfCancellationRequested();
        using var listener = new TcpListener(binding, port);
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(token);
        listener.ExclusiveAddressUse = true;
        listener.Start(backlog: 16);
        int listeningPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        string browserAddress = binding.Equals(IPAddress.Any) ? IPAddress.Loopback.ToString() : binding.ToString();
        string uri = FormattableString.Invariant($"http://{browserAddress}:{listeningPort}/");
        TextWriter log = TextWriter.Synchronized(output);
        await log.WriteLineAsync(uri).ConfigureAwait(false);
        await log.FlushAsync(token).ConfigureAwait(false);
        onReady?.Invoke(new Uri(uri));

        var peers = new List<Task>(ConcurrentConnections);
        try
        {
            while (true)
            {
                peers.RemoveAll(task => task.IsCompletedSuccessfully);
                if (peers.Count >= ConcurrentConnections)
                {
                    Task finished = await Task.WhenAny(peers).WaitAsync(shutdown.Token).ConfigureAwait(false);
                    await finished.ConfigureAwait(false);
                    peers.Remove(finished);
                }

                TcpClient peer = await listener.AcceptTcpClientAsync(shutdown.Token).ConfigureAwait(false);
                peers.Add(HandlePeerAsync(peer, serve, log, shutdown.Token));
            }
        }
        finally
        {
            await shutdown.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(peers).ConfigureAwait(false);
        }
    }

    private static async Task HandlePeerAsync(TcpClient peer,
        Func<Request, TextWriter, CancellationToken, Task<Response>> serve, TextWriter log, CancellationToken stop)
    {
        using (peer)
        using (var request = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            request.CancelAfter(TimeSpan.FromSeconds(15));
            CancellationToken token = request.Token;
            try
            {
                var local = (IPEndPoint)peer.Client.LocalEndPoint!;
                using NetworkStream stream = peer.GetStream();
                Request? data = null;
                try
                {
                    data = await ReadRequestAsync(stream, token).ConfigureAwait(false);
                    if (data is null)
                        return;
                    if (!IsExpectedHost(data.Host, local))
                        throw BadRequest("Open the visual project using its direct address.");

                    Response response = await serve(data, log, token).ConfigureAwait(false);
                    await WriteResponseAsync(stream, response, headersOnly: data.Method == "HEAD", token).ConfigureAwait(false);
                }
                catch (RequestException exception)
                {
                    await WriteResponseAsync(stream, Response.Text(exception.Status, exception.Message),
                        headersOnly: data?.Method == "HEAD", token, exception.AllowedMethods).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is IOException or SocketException ||
                (exception is OperationCanceledException && token.IsCancellationRequested))
            {
                // A disconnected or slow client does not stop the project host.
            }
        }
    }

    private static bool IsExpectedHost(string host, IPEndPoint local)
    {
        string suffix = ":" + local.Port.ToString(CultureInfo.InvariantCulture);
        string address = local.Address.ToString();
        return host.Equals(address + suffix, StringComparison.Ordinal) || (local.Port == 80 && host == address) ||
            (IPAddress.IsLoopback(local.Address) && (host.Equals("localhost" + suffix, StringComparison.OrdinalIgnoreCase) ||
                (local.Port == 80 && host.Equals("localhost", StringComparison.OrdinalIgnoreCase))));
    }

    internal static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken token, int bodyLimit = FormLimit)
    {
        var buffer = new byte[HeaderLimit];
        int read = 0;
        while (read < buffer.Length)
        {
            int previous = read;
            int count = await stream.ReadAsync(buffer.AsMemory(read), token).ConfigureAwait(false);
            if (count == 0)
            {
                if (read == 0)
                    return null;
                throw BadRequest("HTTP request is incomplete.");
            }
            read += count;
            int start = Math.Max(0, previous - 3);
            int marker = buffer.AsSpan(start, read - start).IndexOf("\r\n\r\n"u8);
            if (marker < 0)
                continue;

            int headerEnd = start + marker;
            var (method, route, host, contentType, length, origin) = ParseHeaders(Encoding.Latin1.GetString(buffer, 0, headerEnd), bodyLimit);
            int bodyStart = headerEnd + 4;
            var body = new byte[length];
            int buffered = Math.Min(read - bodyStart, body.Length);
            buffer.AsSpan(bodyStart, buffered).CopyTo(body);
            try
            {
                await stream.ReadExactlyAsync(body.AsMemory(buffered), token).ConfigureAwait(false);
            }
            catch (EndOfStreamException)
            {
                throw BadRequest("HTTP request body is incomplete.");
            }
            return new Request(method, route, host, contentType, body) { Origin = origin };
        }

        throw new RequestException(HttpStatusCode.RequestHeaderFieldsTooLarge, "HTTP headers exceed 16 KiB.");
    }

    private static (string Method, string Route, string Host, string? ContentType, int Length, string? Origin) ParseHeaders(string header, int bodyLimit)
    {
        string[] lines = header.Split("\r\n", StringSplitOptions.None);
        string[] request = lines[0].Split(' ');
        if (request.Length != 3 || !IsToken(request[0]) || !request[1].StartsWith('/') ||
            request[1].Length > 2048 || request[1].Any(c => c is < '!' or > '~') ||
            request[2] is not ("HTTP/1.0" or "HTTP/1.1"))
            throw BadRequest("Expected an HTTP/1.x request with an origin-form target.");

        string? host = null;
        int? length = null;
        string? contentType = null, origin = null;
        foreach (string line in lines.AsSpan(1))
        {
            int separator = line.IndexOf(':');
            if (separator <= 0 || !IsToken(line.AsSpan(0, separator)))
                throw BadRequest("Invalid HTTP header name.");
            string value = line[(separator + 1)..].Trim(' ', '\t');
            if (value.Any(c => (c < ' ' && c != '\t') || c == '\u007f'))
                throw BadRequest("Invalid HTTP header value.");

            switch (line[..separator].ToLowerInvariant())
            {
                case "host":
                    if (host is not null || value.Length == 0)
                        throw BadRequest("Expected one Host header.");
                    host = value;
                    break;
                case "origin":
                    if (origin is not null)
                        throw BadRequest("Expected at most one Origin header.");
                    origin = value;
                    break;
                case "content-length":
                    if (length is not null || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number))
                        throw BadRequest("Invalid Content-Length header.");
                    if (number > bodyLimit)
                        throw new RequestException(HttpStatusCode.RequestEntityTooLarge, bodyLimit == FormLimit ? "Form data exceeds 16 KiB." : "Request too large.");
                    length = (int)number;
                    break;
                case "content-type":
                    if (contentType is not null)
                        throw BadRequest("Expected at most one Content-Type header.");
                    contentType = value;
                    break;
                case "transfer-encoding":
                    throw BadRequest("Only Content-Length request framing is supported.");
                case "expect":
                    throw new RequestException(HttpStatusCode.ExpectationFailed, "This server does not support HTTP expectations.");
            }
        }

        if (host is null)
            throw BadRequest("Expected a Host header.");
        if (request[0] == "POST" && length is null)
            throw new RequestException(HttpStatusCode.LengthRequired, "POST requests require Content-Length.");
        if (request[0] != "POST" && length is > 0)
            throw BadRequest("Only POST requests may contain a body.");

        return (request[0], request[1], host, contentType, length ?? 0, origin);
    }

    internal static async Task WriteResponseAsync(Stream stream, Response response, bool headersOnly,
        CancellationToken token, string? allowedMethods = null, string? allowedOrigin = null)
    {
        string reason = response.Status switch
        {
            HttpStatusCode.OK => "OK",
            HttpStatusCode.Created => "Created",
            HttpStatusCode.NoContent => "No Content",
            HttpStatusCode.BadRequest => "Bad Request",
            HttpStatusCode.Forbidden => "Forbidden",
            HttpStatusCode.NotFound => "Not Found",
            HttpStatusCode.MethodNotAllowed => "Method Not Allowed",
            HttpStatusCode.Conflict => "Conflict",
            HttpStatusCode.LengthRequired => "Length Required",
            HttpStatusCode.RequestEntityTooLarge => "Content Too Large",
            HttpStatusCode.UnsupportedMediaType => "Unsupported Media Type",
            HttpStatusCode.ExpectationFailed => "Expectation Failed",
            HttpStatusCode.RequestHeaderFieldsTooLarge => "Request Header Fields Too Large",
            HttpStatusCode.ServiceUnavailable => "Service Unavailable",
            _ => "Internal Server Error",
        };
        string allowed = allowedMethods is null ? "" : $"Allow: {allowedMethods}\r\n";
        // Only the paired Playground transfer opts in, after checking the exact origin and route.
        string cors = allowedOrigin is null ? "" : $"Access-Control-Allow-Origin: {allowedOrigin}\r\nVary: Origin\r\n" +
            "Access-Control-Allow-Methods: POST\r\nAccess-Control-Allow-Headers: Content-Type\r\n" +
            "Access-Control-Allow-Private-Network: true\r\n";
        string content = response.Status == HttpStatusCode.NoContent ? "" : FormattableString.Invariant(
            $"Content-Type: {response.ContentType}\r\nContent-Length: {response.Body.Length}\r\n");
        const string csp = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
        const string viewerCsp = "; script-src 'self'; img-src 'self' blob:; connect-src 'self'";
        const string hostedCsp = "; img-src data:";
        string scriptPolicy = response.Inspector ? "; script-src 'self'; connect-src 'self'"
            : response.HostedScript ? "; script-src 'self'" : "";
        string resourcePolicy = response.PixelPreview ? "Cross-Origin-Resource-Policy: same-origin\r\n" : "";
        string header = FormattableString.Invariant(
            $"HTTP/1.1 {(int)response.Status} {reason}\r\n{content}{allowed}{cors}") +
            "Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
            "Referrer-Policy: no-referrer\r\n" + resourcePolicy +
            "Content-Security-Policy: " + csp + (response.PixelPreview ? viewerCsp : hostedCsp + scriptPolicy) + "\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), token).ConfigureAwait(false);
        if (!headersOnly && !response.Body.IsEmpty)
            await stream.WriteAsync(response.Body, token).ConfigureAwait(false);
    }

    internal static Dictionary<string, string> ReadForm(Request request, params string[] fieldNames) =>
        ReadForm(request, name => fieldNames.Contains(name, StringComparer.Ordinal));

    internal static Dictionary<string, string> ReadForm(Request request, Func<string, bool> allowField)
    {
        if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/x-www-form-urlencoded",
                StringComparison.OrdinalIgnoreCase))
            throw new RequestException(HttpStatusCode.UnsupportedMediaType, "Expected a URL-encoded form.");

        string form;
        try
        {
            form = StrictUtf8.GetString(request.Body);
        }
        catch (DecoderFallbackException)
        {
            throw BadRequest("Event form is not valid UTF-8.");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string field in form.Split('&'))
        {
            int separator = field.IndexOf('=');
            if (separator <= 0)
                throw BadRequest("Invalid event form.");
            string name = WebUtility.UrlDecode(field[..separator]);
            if (!allowField(name) ||
                !fields.TryAdd(name, WebUtility.UrlDecode(field[(separator + 1)..])))
                throw BadRequest("Invalid or repeated event field.");
        }
        return fields;
    }

    internal static void RequireFormToken(Dictionary<string, string> fields, string token)
    {
        if (!MatchesFormToken(fields.GetValueOrDefault("token"), token))
            throw new RequestException(HttpStatusCode.Forbidden, "Reload the visual project before using the form.");
    }

    internal static bool MatchesFormToken(string? submittedToken, string token) =>
        submittedToken?.Length == token.Length &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(submittedToken), Encoding.ASCII.GetBytes(token));

    private static bool IsToken(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
            return false;
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && !"!#$%&'*+-.^_`|~".Contains(character))
                return false;
        }
        return true;
    }

    private static RequestException BadRequest(string message) => new(HttpStatusCode.BadRequest, message);
}
