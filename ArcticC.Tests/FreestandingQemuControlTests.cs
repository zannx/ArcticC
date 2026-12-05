using System.Text;
using System.Text.Json;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingQemuControlTests
{
    [Fact]
    public async Task ChangesStateOnlyAfterAnIdMatchedStatusQueryAndQuitsWhenMonitorCloses()
    {
        using var session = new FakeMonitor("""
            {"return":{},"id":4}
            {"event":"STOP","timestamp":{"seconds":1,"microseconds":2}}
            {"return":{"running":false,"status":"paused"},"id":5}
            {"return":{},"id":6}
            {"event":"RESUME","timestamp":{"seconds":2,"microseconds":3}}
            {"return":{"running":true,"status":"running"},"id":7}
            {"event":"SHUTDOWN","data":{"guest":false,"reason":"host-qmp-quit"}}
            """);
        CancellationToken token = CancellationToken.None;
        Assert.Equal(FreestandingQemuState.Running, await session.Control.InitializeAsync(token));
        Assert.Equal(FreestandingQemuState.Paused, await session.Control.PauseAsync(token));
        Assert.Equal(FreestandingQemuState.Running, await session.Control.ResumeAsync(token));
        await session.Control.QuitAsync(token);

        Assert.Equal(["qmp_capabilities", "query-block", "query-status", "stop", "query-status", "cont", "query-status", "quit"],
            session.Commands.Select(command => command.GetProperty("execute").GetString()));
        Assert.Equal(Enumerable.Range(1, 8), session.Commands.Select(command => command.GetProperty("id").GetInt32()));
        await Assert.ThrowsAsync<IOException>(() => session.Control.QueryStateAsync(token));
    }

    [Fact]
    public async Task RejectsABlockDeviceForADisklessLaunch()
    {
        using var session = new FakeMonitor("", initialReplies: """
            {"QMP":{}}
            {"return":{},"id":1}
            {"return":[{"device":"unexpected"}],"id":2}
            """);
        Exception failure = await Assert.ThrowsAsync<IOException>(() => session.Control.InitializeAsync(CancellationToken.None));
        Assert.Contains("blokovno napravo", failure.Message);
        Assert.Equal(2, session.Commands.Count);
    }

    [Fact]
    public async Task MismatchedRequestIdInvalidatesTheControlChannel()
    {
        using var session = new FakeMonitor("""{"return":{},"id":104}""");
        CancellationToken token = CancellationToken.None;
        await session.Control.InitializeAsync(token);
        Exception failure = await Assert.ThrowsAsync<IOException>(() => session.Control.PauseAsync(token));
        Assert.Contains("identifikatorjem", failure.Message);
        await Assert.ThrowsAsync<IOException>(() => session.Control.QueryStateAsync(token));
        Assert.Equal(4, session.Commands.Count);
    }

    [Fact]
    public async Task AcknowledgedStopWithoutAPauseCanStillBeRequeried()
    {
        using var session = new FakeMonitor("""
            {"return":{},"id":4}
            {"return":{"running":true,"status":"running"},"id":5}
            {"return":{"running":false,"status":"internal-error"},"id":6}
            {"return":{"running":false,"status":"shutdown"},"id":7}
            """);
        CancellationToken token = CancellationToken.None;
        await session.Control.InitializeAsync(token);
        await Assert.ThrowsAsync<IOException>(() => session.Control.PauseAsync(token));
        Assert.Equal(FreestandingQemuState.Unexpected, await session.Control.QueryStateAsync(token));
        Assert.Equal(FreestandingQemuState.Stopped, await session.Control.QueryStateAsync(token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CapturesOnlyCompletePngAndRemovesTheScratchFile(bool complete)
    {
        byte[] image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a728AAAAASUVORK5CYII=");
        using var session = new FakeMonitor("""{"return":{},"id":4}""", (request, workspace) =>
        {
            if (request.GetProperty("execute").GetString() != "screendump")
                return;
            JsonElement arguments = request.GetProperty("arguments");
            Assert.Equal("png", arguments.GetProperty("format").GetString());
            string file = arguments.GetProperty("filename").GetString()!;
            Assert.Equal(file, Path.GetFileName(file));
            File.WriteAllBytes(Path.Combine(workspace, file), complete ? image : image[..^1]);
        });
        CancellationToken token = CancellationToken.None;
        await session.Control.InitializeAsync(token);
        if (complete)
            Assert.Equal(image, await session.Control.CaptureAsync(token));
        else
            await Assert.ThrowsAsync<IOException>(() => session.Control.CaptureAsync(token));
        Assert.Empty(Directory.GetFiles(session.Workspace));
    }

    private sealed class FakeMonitor : IDisposable
    {
        private readonly StreamWriter input;
        private readonly StreamReader output;

        internal FakeMonitor(string replies, Action<JsonElement, string>? onCommand = null, string initialReplies = """
            {"QMP":{}}
            {"return":{},"id":1}
            {"return":[],"id":2}
            {"return":{"running":true,"status":"running"},"id":3}
            """)
        {
            Workspace = Directory.CreateTempSubdirectory("arcticc-qmp-test-").FullName;
            output = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(initialReplies + "\n" + replies)));
            input = new RequestWriter(command =>
            {
                using JsonDocument document = JsonDocument.Parse(command);
                Commands.Add(document.RootElement.Clone());
                onCommand?.Invoke(document.RootElement, Workspace);
            });
            Control = new FreestandingQemuControl(output, input, Workspace);
        }

        internal string Workspace { get; }
        internal List<JsonElement> Commands { get; } = [];
        internal FreestandingQemuControl Control { get; }

        public void Dispose()
        {
            output.Dispose();
            input.Dispose();
            Directory.Delete(Workspace);
        }

        private sealed class RequestWriter(Action<string> record) : StreamWriter(Stream.Null)
        {
            public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                record(buffer.ToString());
                return Task.CompletedTask;
            }
        }
    }
}
