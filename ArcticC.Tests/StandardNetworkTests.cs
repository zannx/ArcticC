using System.Net;
using System.Net.Sockets;
using System.Text;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class StandardNetworkTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProgramCancellationInterruptsPendingNetworkRead(bool http)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var stop = new CancellationTokenSource();
        string source = http
            ? $$"""import "std:http" as client; client.get("http://127.0.0.1:{{port}}/", 60000);"""
            : $$"""import "std:net" as client; client.exchange("127.0.0.1", {{port}}, "hello", 60000);""";
        var interpreter = new Interpreter(TextWriter.Null, TextReader.Null, TextWriter.Null, [], stop.Token);
        var program = Parser.Parse(Lexer.Tokenize(source));
        Task running = Task.Run(() => interpreter.Execute(program));

        using var peer = await listener.AcceptTcpClientAsync(deadline.Token);
        using var stream = peer.GetStream();
        Assert.True(await stream.ReadAsync(new byte[128], deadline.Token) > 0);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task TcpExchangeSendsEofAndReceivesUtf8()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        Task<(int ExitCode, string Output, string Error)> program = Task.Run(() => Run($$"""
            import "std:net" as net;
            izpisi(net.exchange("127.0.0.1", {{port}}, "Živjo", 4000));
            """));

        using TcpClient peer = await listener.AcceptTcpClientAsync(timeout.Token);
        using NetworkStream stream = peer.GetStream();
        using var captured = new MemoryStream();
        await stream.CopyToAsync(captured, timeout.Token);
        await stream.WriteAsync("čao"u8.ToArray(), timeout.Token);
        peer.Client.Shutdown(SocketShutdown.Send);

        var result = await program.WaitAsync(timeout.Token);
        Assert.Equal("Živjo", Encoding.UTF8.GetString(captured.ToArray()));
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("čao", result.Output);
    }

    [Fact]
    public async Task HttpClientReturnsNonSuccessStatusBodyAndPreservesQuery()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        Task<(int ExitCode, string Output, string Error)> program = Task.Run(() => Run($$"""
            import "std:http" as http;
            response = http.get("http://127.0.0.1:{{port}}/pot?x=3", 4000);
            izpisi(response.status + "|" + response.body);
            """));

        using TcpClient peer = await listener.AcceptTcpClientAsync(timeout.Token);
        using NetworkStream stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        string? request = await reader.ReadLineAsync(timeout.Token);
        while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }

        byte[] body = "Ni najdeno č"u8.ToArray();
        string headers = $"HTTP/1.1 404 Not Found\r\nContent-Type: text/plain\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), timeout.Token);
        await stream.WriteAsync(body, timeout.Token);

        var result = await program.WaitAsync(timeout.Token);
        Assert.Equal("GET /pot?x=3 HTTP/1.1", request);
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("404|Ni najdeno č", result.Output);
    }

    private static (int ExitCode, string Output, string Error) Run(string source)
    {
        using var input = new StringReader(source);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(["run", "-"], input, output, error, false);
        return (exitCode, output.ToString(), error.ToString());
    }
}
