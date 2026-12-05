using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingQemuSessionTests
{
    private static readonly string Image = Path.Combine(Path.GetTempPath(), "ArcticC", "lastni disk, č.img");

    [Fact]
    public void BlockValidationRequiresNoUnconfiguredDevice()
    {
        Assert.True(FreestandingQemuSession.HasExpectedBlockDevices(JsonSerializer.SerializeToElement(Array.Empty<object>()), null));
        Assert.False(FreestandingQemuSession.HasExpectedBlockDevices(JsonSerializer.SerializeToElement(new[] { Device() }), null));
        Assert.False(FreestandingQemuSession.HasExpectedBlockDevices(JsonSerializer.SerializeToElement(new { }), null));
    }

    [Fact]
    public void BlockValidationAcceptsExactlyTheConfiguredRawImage()
    {
        Assert.True(Expected(Device()));
        Assert.False(Expected());
        Assert.False(Expected(Device(), Device()));
        Assert.False(Expected(Device(), JsonSerializer.SerializeToElement(new { removable = true })));
        Assert.False(Expected(Device(file: Path.Combine(Path.GetDirectoryName(Image)!, "other.img"))));
        Assert.False(Expected(Device(file: Path.GetFileName(Image))));
        Assert.False(Expected(Device(node: "other-device")));
        Assert.False(Expected(Device(driver: "host_device")));
        Assert.False(Expected(Device(backingDepth: 1)));
        Assert.False(Expected(Device(size: 512)));
        Assert.False(Expected(JsonSerializer.SerializeToElement(new { inserted = false })));
    }

    [Theory]
    [InlineData("", "Pending")]
    [InlineData("GUI ready", "Pending")]
    [InlineData("GUI ready\r", "Pending")]
    [InlineData("GUI unavailable", "Pending")]
    [InlineData("text GUI ready\nGUI unavailable in a comment\n", "Pending")]
    [InlineData("GUI ready \nGUI unavailable\r\r\n", "Pending")]
    [InlineData("GUI ready\n", "Ready")]
    [InlineData("ACAPP install ready\r\nGUI ready\r\nextra", "Ready")]
    [InlineData("GUI unavailable\n", "Unavailable")]
    [InlineData("noise\nGUI unavailable\r\nGUI ready\n", "Unavailable")]
    public void FramebufferStartupRequiresACompleteExactLine(string serial, string expected) =>
        Assert.Equal(expected, FreestandingQemuSession.ReadGraphicsStartupStatus(Encoding.UTF8.GetBytes(serial)).ToString());

    [Fact]
    public async Task SerialCheckpointRequiresAnExactNewLineAndSkipsInputAcknowledgements()
    {
        using var serial = new SerialWorkspace();
        const string line = "GUI result: Čšž";
        string beforeInput = line + "\nold line: ";
        string earlierLookalikes = line + "\n" + line + " \n" + "Gui result: Čšž\n";
        string afterInput = "\u001eMGUI result: \u001ePČšž\r\u001eR\n";
        string throughMatch = beforeInput + earlierLookalikes + afterInput;
        serial.Write(throughMatch + "restored serial\n");

        long offset = await FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, line,
            Encoding.UTF8.GetByteCount(beforeInput), Task.FromResult(0), CancellationToken.None);
        Assert.Equal(Encoding.UTF8.GetByteCount(throughMatch), offset);
        long next = await FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, "restored serial", offset,
            Task.FromResult(0), CancellationToken.None);
        Assert.Equal(Encoding.UTF8.GetByteCount(throughMatch + "restored serial\n"), next);
    }

    [Fact]
    public async Task SerialWaitDoesNotMatchUntilAnAckCrossingReadBuffersAndTheNewlineHaveArrived()
    {
        using var serial = new SerialWorkspace();
        string prefix = new string('x', 4094) + "\n\u001e";
        serial.Write(prefix);
        var noExit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task<long> waiting = FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, "complete", prefix.Length,
            noExit.Task, deadline.Token);
        Assert.False(waiting.IsCompleted);

        using (var append = new FileStream(serial.LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            await append.WriteAsync("Kcomplete\r\n"u8.ToArray(), deadline.Token);

        Assert.Equal(prefix.Length + 11, await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData("expected")]
    [InlineData("expected\r")]
    [InlineData("unexpected\nexpected suffix\n")]
    [InlineData("ex\u001eZpected\n")]
    public async Task EarlyGuestExitFailsWhenCompleteExactSerialEvidenceIsMissing(string transcript)
    {
        using var serial = new SerialWorkspace();
        serial.Write(transcript);
        IOException error = await Assert.ThrowsAsync<IOException>(() =>
            FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, "expected", 0, Task.FromResult(17), CancellationToken.None));
        Assert.Contains("exited (17)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SerialWaitHasABoundedSearchAndHonorsCancellation()
    {
        using var serial = new SerialWorkspace();
        serial.Write(new string('x', 1024 * 1024) + "\nexpected\n");
        IOException error = await Assert.ThrowsAsync<IOException>(() =>
            FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, "expected", 0, Task.FromResult(0), CancellationToken.None));
        Assert.Contains("1048576 bytes", error.Message, StringComparison.Ordinal);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FreestandingQemuSession.WaitForSerialLineAsync(serial.Root, "expected", 0, Task.FromResult(0),
                new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task RawEvidencePreservesAckBytesAndExplicitlyReportsItsLimit()
    {
        using var serial = new SerialWorkspace();
        FreestandingSerialEvidence empty = await FreestandingQemuSession.ReadSerialEvidenceAsync(serial.Root, CancellationToken.None);
        Assert.Empty(empty.Bytes);
        Assert.False(empty.Truncated);

        string exact = "one\u001eM\r\ntwo\n";
        serial.Write(exact);
        FreestandingSerialEvidence complete = await FreestandingQemuSession.ReadSerialEvidenceAsync(serial.Root, CancellationToken.None);
        Assert.Equal(Encoding.UTF8.GetBytes(exact), complete.Bytes);
        Assert.False(complete.Truncated);

        int limit = FreestandingQemuSession.MaximumSerialEvidenceBytes;
        serial.Write(exact + new string('x', limit));
        FreestandingSerialEvidence truncated = await FreestandingQemuSession.ReadSerialEvidenceAsync(serial.Root, CancellationToken.None);
        Assert.Equal(limit, truncated.Bytes.Length);
        Assert.Equal(Encoding.UTF8.GetBytes(exact), truncated.Bytes[..exact.Length]);
        Assert.True(truncated.Truncated);
    }

    [Fact]
    public async Task IdleCleanExitStopsWaitingAndLeavesFutureChangesAvailable()
    {
        Channel<bool> changes = Channel.CreateBounded<bool>(1);
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> waiting = FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, exit.Task, CancellationToken.None);
        Assert.False(waiting.IsCompleted);

        exit.SetResult(0);
        Assert.False(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.True(changes.Writer.TryWrite(true));
        Assert.True(await FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(changes.Reader.TryRead(out _));
    }

    [Fact]
    public async Task FileChangeCanStartReloadBeforePreviousGuestExits()
    {
        Channel<bool> changes = Channel.CreateBounded<bool>(1);
        var previousGuest = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> waiting = FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, previousGuest.Task, CancellationToken.None);

        Assert.True(changes.Writer.TryWrite(true));
        Assert.True(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(changes.Reader.TryRead(out _));
        previousGuest.SetResult(1);

        var currentGuest = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        waiting = FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, currentGuest.Task, CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        currentGuest.SetResult(0);
        Assert.False(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task IdleGuestFailureReportsExitCodeAndUserCancellationTakesPriority()
    {
        Channel<bool> changes = Channel.CreateBounded<bool>(1);
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> waiting = FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, exit.Task, CancellationToken.None);
        exit.SetResult(17);
        IOException failure = await Assert.ThrowsAsync<IOException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("17", failure.Message, StringComparison.Ordinal);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FreestandingReloadingPreview.WaitForChangeAsync(changes.Reader, exit.Task, new CancellationToken(canceled: true)));
    }

    private static bool Expected(params JsonElement[] devices) =>
        FreestandingQemuSession.HasExpectedBlockDevices(JsonSerializer.SerializeToElement(devices), Image);

    private sealed class SerialWorkspace : IDisposable
    {
        private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("arcticc-serial-test-");

        internal string Root => scratch.FullName;
        internal string LogPath => Path.Combine(Root, "serial.log");
        internal void Write(string text) => File.WriteAllBytes(LogPath, Encoding.UTF8.GetBytes(text));

        public void Dispose()
        {
            File.Delete(LogPath);
            scratch.Delete();
        }
    }

    private static JsonElement Device(string? file = null, string node = "arcticc-storage", string driver = "raw",
        int backingDepth = 0, long size = FreestandingDiskImage.ImageSize) =>
        JsonSerializer.SerializeToElement(new
        {
            device = "",
            qdev = "/machine/unattached/device[0]",
            removable = false,
            inserted = new Dictionary<string, object>
            {
                ["file"] = file ?? Image,
                ["node-name"] = node,
                ["drv"] = driver,
                ["backing_file_depth"] = backingDepth,
                ["image"] = new Dictionary<string, object> { ["virtual-size"] = size },
            },
        });
}
