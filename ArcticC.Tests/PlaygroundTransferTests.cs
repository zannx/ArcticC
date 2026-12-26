using ArcticC.Projects;
using ArcticC.Tooling;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcticC.Tests;

public sealed class PlaygroundTransferTests
{
    private const string Playground = "https://zannx.github.io";
    private const string ContentType = "application/octet-stream";
    private static readonly byte[] ProgramBytes = "izpiši(\"Živjo!\");\r\n"u8.ToArray();

    private sealed class PairingOutput : StringWriter
    {
        internal TaskCompletionSource<string> Flushed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushed.TrySetResult(ToString().TrimEnd());
            return Task.CompletedTask;
        }
    }

    private static async Task ExerciseAsync(bool isPublic, Func<HttpClient, string, CancellationToken, Task> test,
        byte[]? expected = null, bool verifyClosed = false)
    {
        using var output = new PairingOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task<byte[]> receiver = PlaygroundTransfer.ReceiveAsync("Snow-Man", isPublic, output, stop.Token);
        try
        {
            if (await Task.WhenAny(output.Flushed.Task, receiver) == receiver)
                await receiver;
            string line = await output.Flushed.Task.WaitAsync(stop.Token);
            var match = Regex.Match(line, @"\APairing code: ([0-9]{1,5})-([A-F0-9]{32})\z");
            Assert.True(match.Success);
            var address = new Uri($"http://127.0.0.1:{match.Groups[1].Value}");
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address };
            string path = $"/arcticc/{match.Groups[2].Value}/Snow-Man/{(isPublic ? "public" : "private")}";
            await test(client, path, stop.Token);
            Assert.Equal(expected ?? ProgramBytes, await receiver);
            Assert.Equal(line, output.ToString().TrimEnd()); // No source or request details in CLI output.
            if (verifyClosed)
                await Assert.ThrowsAsync<HttpRequestException>(() => SendAsync(client, path, stop.Token));
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, CancellationToken token,
        string? origin = Playground, string? host = null, byte[]? body = null, string? type = ContentType,
        HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        request.Headers.Host = host;
        if (request.Method == HttpMethod.Post)
        {
            request.Content = new ByteArrayContent(body ?? ProgramBytes);
            if (type is not null)
                request.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        }
        if (request.Method == HttpMethod.Options)
        {
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type");
            request.Headers.Add("Access-Control-Request-Private-Network", "true");
        }
        return await client.SendAsync(request, token);
    }

    [Theory]
    [InlineData(Playground, true)]
    [InlineData("http://127.0.0.1:8080", false)]
    [InlineData("http://localhost:55443", false)]
    public Task PairsOnceWithAnExactOriginAndVisibility(string origin, bool isPublic) =>
        ExerciseAsync(isPublic, async (client, path, token) =>
        {
            using var preflight = await SendAsync(client, path, token, origin, method: HttpMethod.Options);
            Assert.Equal(HttpStatusCode.NoContent, preflight.StatusCode);
            Assert.Equal(origin, Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("POST", Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Methods")));
            Assert.Equal("Content-Type", Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Headers")));
            Assert.Equal("true", Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Private-Network")));
            Assert.True(preflight.Headers.CacheControl?.NoStore);

            using var response = await SendAsync(client, path, token, origin);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("received", await response.Content.ReadAsStringAsync(token));
        });

    [Fact]
    public Task RejectsWrongOriginHostKeyNameAndVisibilityWithoutConsumingTheCode() =>
        ExerciseAsync(false, async (client, path, token) =>
        {
            static void Rejected(HttpResponseMessage response)
            {
                using (response)
                {
                    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                    Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
                }
            }

            foreach (string? origin in new[] { null, "null", Playground + ".invalid", Playground + "/",
                     Playground + "/ArcticC/", "https://other.github.io", "http://zannx.github.io",
                     "http://localhost:65536", "http://localhost:0", "http://localhost:8080/other",
                     "http://127.0.0.1:80@other.invalid", "http://127.1:8080", "http://127.0.0.1.invalid:8080" })
                Rejected(await SendAsync(client, path, token, origin));
            Rejected(await SendAsync(client, path, token, "https://example.invalid", method: HttpMethod.Options));
            Rejected(await SendAsync(client, path, token, host: $"localhost:{client.BaseAddress!.Port}"));
            Rejected(await SendAsync(client, path, token, host: "127.0.0.1:1"));
            Rejected(await SendAsync(client, path.Replace("Snow-Man", "snow-man"), token));
            Rejected(await SendAsync(client, path.Replace("private", "public"), token));
            Rejected(await SendAsync(client, path + "?value=1", token));
            Rejected(await SendAsync(client, path[..9] + (path[9] == 'F' ? "0" : "F") + path[10..], token));
            using var accepted = await SendAsync(client, path, token);
            accepted.EnsureSuccessStatusCode();
        }, verifyClosed: true);

    [Fact]
    public Task RejectsInvalidSourceAndAcceptsMultibyteTextUpToTheCharacterLimit()
    {
        byte[] valid = Encoding.UTF8.GetBytes(new string('Ž', 32768));
        return ExerciseAsync(false, async (client, path, token) =>
        {
            using var get = await SendAsync(client, path, token, method: HttpMethod.Get);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
            foreach (string? type in new[] { null, "text/plain", "application/json" })
            {
                using var wrongType = await SendAsync(client, path, token, type: type);
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
            }
            byte[][] invalid = [[], [0xff], " \n"u8.ToArray(), "a\0b"u8.ToArray(),
                Encoding.UTF8.GetBytes(new string('a', 32769))];
            foreach (byte[] bytes in invalid)
            {
                using var response = await SendAsync(client, path, token, body: bytes);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }
            using var accepted = await SendAsync(client, path, token, body: valid);
            accepted.EnsureSuccessStatusCode();
        }, valid);
    }

    [Fact]
    public async Task ParserRejectsOversizeFramingAndDuplicateOriginsBeforeReadingTheBody()
    {
        const string prefix = "POST / HTTP/1.1\r\nHost: 127.0.0.1:8080\r\nOrigin: http://localhost:8080\r\n";
        foreach (var (header, expected) in new[] {
            ("Content-Length: 131073", HttpStatusCode.RequestEntityTooLarge),
            ("Origin: http://localhost:8080\r\nContent-Length: 0", HttpStatusCode.BadRequest) })
        {
            using var request = new MemoryStream(Encoding.ASCII.GetBytes(prefix + header + "\r\n\r\n"));
            var ex = await Assert.ThrowsAsync<VisualHttp.RequestException>(() =>
                VisualHttp.ReadRequestAsync(request, CancellationToken.None, 128 * 1024));
            Assert.Equal(expected, ex.Status);
        }
    }

    [Fact]
    public async Task CancellationEndsPairingWithoutTransferringAnything()
    {
        using var output = new PairingOutput();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var receive = PlaygroundTransfer.ReceiveAsync("Snow-Man", false, output, stop.Token);
        await output.Flushed.Task.WaitAsync(stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receive.WaitAsync(TimeSpan.FromSeconds(3)));
    }
}
