using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ArcticC.Projects;

namespace ArcticC.Tooling;

// One browser-to-CLI handoff. No files, credentials or repository operations here.
internal static class PlaygroundTransfer
{
    internal static async Task<byte[]> ReceiveAsync(string repo, bool isPublic, TextWriter output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(180));
        using var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        listener.Start(backlog: 8);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string host = FormattableString.Invariant($"127.0.0.1:{port}");
        string key = RandomNumberGenerator.GetHexString(32);
        string route = $"/arcticc/{key}/{repo}/{(isPublic ? "public" : "private")}";
        await output.WriteLineAsync(FormattableString.Invariant($"Pairing code: {port}-{key}")).ConfigureAwait(false);
        await output.FlushAsync(lifetime.Token).ConfigureAwait(false);

        // Process one request at a time so two submissions cannot claim the same code.
        while (true)
        {
            using TcpClient peer = await listener.AcceptTcpClientAsync(lifetime.Token).ConfigureAwait(false);
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var stream = peer.GetStream();
                byte[]? body = await ReadSubmissionAsync(stream, host, route, request.Token).ConfigureAwait(false);
                if (body is not null)
                    return body;
            }
            catch (Exception ex) when (ex is IOException or SocketException ||
                ex is OperationCanceledException && request.IsCancellationRequested)
            {
                // A disconnected or slow client does not consume the code or extend the deadline.
                lifetime.Token.ThrowIfCancellationRequested();
            }
        }
    }

    private static bool AllowedOrigin(string origin)
    {
        // Pages sends the account origin. Project paths are never part of the Origin header.
        if (origin == "https://zannx.github.io")
            return true;
        // Match literal browser origins, without accepting alternate IP spellings, user info or paths.
        int separator = origin.LastIndexOf(':');
        if (separator <= 0 || origin[..separator] is not ("http://127.0.0.1" or "http://localhost"))
            return false;
        string port = origin[(separator + 1)..];
        return ushort.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number) &&
            number > 0 && number.ToString(CultureInfo.InvariantCulture) == port;
    }

    private static async Task<byte[]?> ReadSubmissionAsync(Stream stream, string host, string route, CancellationToken token)
    {
        VisualHttp.Request? data = null;
        string? origin = null;
        try
        {
            data = await VisualHttp.ReadRequestAsync(stream, token, 128 * 1024).ConfigureAwait(false);
            if (data is null)
                return null;
            if (data.Host != host || data.Origin is null || !AllowedOrigin(data.Origin) ||
                !VisualHttp.MatchesFormToken(data.Route, route))
                throw new VisualHttp.RequestException(HttpStatusCode.Forbidden, "Pairing rejected.");
            origin = data.Origin;
            if (data.Method == "OPTIONS")
            {
                await VisualHttp.WriteResponseAsync(stream, VisualHttp.Response.Text(HttpStatusCode.NoContent, ""),
                    true, token, allowedOrigin: origin).ConfigureAwait(false);
                return null;
            }
            if (data.Method != "POST")
                throw new VisualHttp.RequestException(HttpStatusCode.MethodNotAllowed, "Expected POST.", "POST, OPTIONS");
            if (!string.Equals(data.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
                throw new VisualHttp.RequestException(HttpStatusCode.UnsupportedMediaType, "Expected application/octet-stream.");
            try
            {
                GitHubCommand.ValidateSource(data.Body);
            }
            catch (InvalidDataException)
            {
                throw new VisualHttp.RequestException(HttpStatusCode.BadRequest, "Invalid source.");
            }
            await VisualHttp.WriteResponseAsync(stream, VisualHttp.Response.Text(HttpStatusCode.OK, "received"),
                false, token, allowedOrigin: origin).ConfigureAwait(false);
            return data.Body;
        }
        catch (VisualHttp.RequestException ex)
        {
            await VisualHttp.WriteResponseAsync(stream, VisualHttp.Response.Text(ex.Status, ex.Message),
                data?.Method == "HEAD", token, ex.AllowedMethods, origin).ConfigureAwait(false);
            return null;
        }
    }
}
