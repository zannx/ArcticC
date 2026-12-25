using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const int NetworkBodyLimit = 4 * 1024 * 1024;
    private const int NetworkHeaderLimit = 16 * 1024;
    private const int NetworkTimeoutLimit = 60_000;
    private static readonly UTF8Encoding NetworkUtf8 = new(false, true);
    private static readonly Lazy<HttpClient> StandardHttpClient = new(() => new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        UseProxy = false,
        MaxResponseHeadersLength = 64,
        SslOptions = { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    });

    private object? CallStandardNetwork(string operation, object?[] args, SourceSpan span)
    {
        int arity = operation switch
        {
            "net.resolve" or "http.valueType" => 1,
            "http.get" => 2,
            "net.exchange" or "http.post" or "http.serveOnce" => 4,
            _ => throw new LanguageException(span, $"Unknown standard library operation '{operation}'."),
        };
        if (args.Length != arity)
            throw new LanguageException(span, $"'{operation}' expects {arity} argument(s).");

        try
        {
            switch (operation)
            {
                case "http.valueType":
                    return args[0] switch
                    {
                        null => "null", decimal => "number", string => "string", bool => "boolean",
                        ListValue or ArrayValue => "array", DictionaryValue => "object", _ => "other",
                    };
                case "net.resolve":
                    string host = RequireNetworkIdentifier(args[0], "Host", 253, span, allowSpace: false);
                    var addresses = Dns.GetHostAddressesAsync(host, executionCancellation).GetAwaiter().GetResult();
                    return new ArrayValue(addresses.Select(address => address.ToString())
                        .Distinct(StringComparer.Ordinal).Take(64).Cast<object?>().ToArray());
                case "net.exchange":
                    host = RequireNetworkIdentifier(args[0], "Host", 253, span, allowSpace: false);
                    int port = RequireNetworkInteger(args[1], "Port", 65535, span);
                    byte[] request = RequireNetworkBody(args[2], span);
                    return ExchangeTcpAsync(host, port, request, RequireNetworkTimeout(args[3], span))
                        .GetAwaiter().GetResult();
                case "http.get":
                    return RequestHttpAsync(RequireNetworkUrl(args[0], span), null, null,
                        RequireNetworkTimeout(args[1], span)).GetAwaiter().GetResult();
                case "http.post":
                    return RequestHttpAsync(RequireNetworkUrl(args[0], span),
                        RequireNetworkIdentifier(args[1], "Content type", 200, span, allowSpace: true),
                        RequireNetworkBody(args[2], span), RequireNetworkTimeout(args[3], span))
                        .GetAwaiter().GetResult();
                case "http.serveOnce":
                    return ServeHttpOnceAsync(RequireNetworkInteger(args[0], "Port", 65535, span),
                        RequireNetworkIdentifier(args[1], "Content type", 200, span, allowSpace: true),
                        RequireNetworkBody(args[2], span), RequireNetworkTimeout(args[3], span))
                        .GetAwaiter().GetResult();
                default:
                    throw new InvalidOperationException();
            }
        }
        catch (OperationCanceledException) when (!executionCancellation.IsCancellationRequested)
        {
            throw new LanguageException(span, $"'{operation}' timed out.");
        }
        catch (Exception exception) when (exception is HttpRequestException or SocketException
            or IOException or ArgumentException)
        {
            executionCancellation.ThrowIfCancellationRequested();
            throw new LanguageException(span, $"'{operation}' failed: {exception.Message}");
        }
    }

    private static int RequireNetworkTimeout(object? value, SourceSpan span) =>
        RequireNetworkInteger(value, "Timeout in milliseconds", NetworkTimeoutLimit, span);

    private static int RequireNetworkInteger(object? value, string name, int maximum, SourceSpan span)
    {
        if (value is not decimal number || number < 1 || number > maximum || decimal.Truncate(number) != number)
            throw new LanguageException(span, $"{name} must be an integer from 1 to {maximum}.");
        return (int)number;
    }

    private static string RequireNetworkIdentifier(object? value, string name, int maximum, SourceSpan span,
        bool allowSpace)
    {
        int minimum = allowSpace ? ' ' : '!';
        if (value is not string text || text.Length == 0 || text.Length > maximum ||
            text.Any(character => character < minimum || character > '~'))
            throw new LanguageException(span, $"{name} must contain 1 to {maximum} printable ASCII characters.");
        return text;
    }

    private static byte[] RequireNetworkBody(object? value, SourceSpan span)
    {
        if (value is not string text)
            throw new LanguageException(span, "Network body must be a string.");
        if (NetworkUtf8.GetByteCount(text) > NetworkBodyLimit)
            throw new LanguageException(span, "Network body exceeds 4 MiB.");
        return NetworkUtf8.GetBytes(text);
    }

    private static Uri RequireNetworkUrl(object? value, SourceSpan span)
    {
        string text = RequireNetworkIdentifier(value, "URL", 4096, span, allowSpace: false);
        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        ReadOnlySpan<char> authority = scheme < 0 ? [] : text.AsSpan(scheme + 3);
        int authorityEnd = authority.IndexOfAny('/', '?');
        if (authorityEnd >= 0)
            authority = authority[..authorityEnd];
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
            uri.Scheme is not ("http" or "https") || !uri.IsWellFormedOriginalString() ||
            authority.IsEmpty || authority.Contains('@') || uri.Port == 0 || text.Contains('#'))
            throw new LanguageException(span, "URL must be an absolute HTTP or HTTPS URL without user info or fragments.");
        return uri;
    }

    private CancellationTokenSource NetworkDeadline(int timeout)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(executionCancellation);
        source.CancelAfter(timeout);
        return source;
    }

    private async Task<string> ExchangeTcpAsync(string host, int port, byte[] request, int timeout)
    {
        using var cancellation = NetworkDeadline(timeout);
        using var client = new TcpClient();
        await client.ConnectAsync(host, port, cancellation.Token).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(request, cancellation.Token).ConfigureAwait(false);
        client.Client.Shutdown(SocketShutdown.Send);
        return await ReadNetworkBodyAsync(stream, cancellation.Token).ConfigureAwait(false);
    }

    private async Task<ArrayValue> RequestHttpAsync(Uri uri, string? contentType, byte[]? body, int timeout)
    {
        using var cancellation = NetworkDeadline(timeout);
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        using HttpResponseMessage response = await StandardHttpClient.Value.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellation.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength > NetworkBodyLimit)
            throw new IOException("Response body exceeds 4 MiB.");
        using Stream stream = await response.Content.ReadAsStreamAsync(cancellation.Token).ConfigureAwait(false);
        string responseBody = await ReadNetworkBodyAsync(stream, cancellation.Token).ConfigureAwait(false);
        return new ArrayValue([(decimal)(int)response.StatusCode, responseBody]);
    }

    private static async Task<string> ReadNetworkBodyAsync(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) != 0)
        {
            if (read > NetworkBodyLimit - buffer.Length)
                throw new IOException("Response body exceeds 4 MiB.");
            buffer.Write(chunk, 0, read);
        }
        return NetworkUtf8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    private async Task<ArrayValue> ServeHttpOnceAsync(int port, string contentType, byte[] body, int timeout)
    {
        using var cancellation = NetworkDeadline(timeout);
        using var listener = new TcpListener(IPAddress.Loopback, port);
        if (OperatingSystem.IsWindows())
            listener.ExclusiveAddressUse = true;
        else
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start(backlog: 1);
        using TcpClient peer = await listener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
        using NetworkStream stream = peer.GetStream();
        string header = await ReadHttpRequestAsync(stream, cancellation.Token).ConfigureAwait(false);
        (string method, string target) = ParseLoopbackRequest(header);
        string response = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length.ToString(CultureInfo.InvariantCulture)}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellation.Token).ConfigureAwait(false);
        if (method == "GET")
            await stream.WriteAsync(body, cancellation.Token).ConfigureAwait(false);

        return new ArrayValue([method, target]);
    }

    private static async Task<string> ReadHttpRequestAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[NetworkHeaderLimit];
        int length = 0;
        while (length < header.Length)
        {
            int read = await stream.ReadAsync(header.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0)
                break;
            int start = Math.Max(0, length - 3);
            length += read;
            int end = header.AsSpan(start, length - start).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                if (header.AsSpan(0, start + end).Contains((byte)0))
                    throw new IOException("Invalid NUL in HTTP request header.");
                return Encoding.Latin1.GetString(header, 0, start + end);
            }
        }
        throw new IOException("Incomplete HTTP request or request headers exceed 16 KiB.");
    }

    private static (string Method, string Target) ParseLoopbackRequest(string header)
    {
        string[] lines = header.Split("\r\n", StringSplitOptions.None);
        string[] request = lines[0].Split(' ');
        if (request.Length != 3 || request[0] is not ("GET" or "HEAD") ||
            !request[1].StartsWith('/') || request[1].Any(character => character is < '!' or > '~') ||
            request[2] is not ("HTTP/1.0" or "HTTP/1.1"))
            throw new IOException("Expected an HTTP/1.x GET or HEAD request with an origin-form target.");

        foreach (string line in lines.AsSpan(1))
        {
            int separator = line.IndexOf(':');
            if (separator <= 0 || char.IsWhiteSpace(line[0]))
                throw new IOException("Invalid HTTP request header.");
            ReadOnlySpan<char> name = line.AsSpan(0, separator).Trim();
            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                 !line.AsSpan(separator + 1).Trim().SequenceEqual("0")))
                throw new IOException("This HTTP listener accepts requests without a body.");
        }
        return (request[0], request[1]);
    }
}
