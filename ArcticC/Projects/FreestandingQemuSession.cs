using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal sealed record FreestandingSerialEvidence(byte[] Bytes, bool Truncated);

internal sealed class FreestandingQemuStartupExitException(int processId, DateTimeOffset startTimeUtc,
    DateTimeOffset exitTimeUtc, int exitCode, string[] arguments, Exception inner)
    : IOException($"QEMU se je med zagonom končal s kodo {exitCode}.", inner)
{
    internal int ProcessId { get; } = processId;
    internal DateTimeOffset StartTimeUtc { get; } = startTimeUtc;
    internal DateTimeOffset ExitTimeUtc { get; } = exitTimeUtc;
    internal int ExitCode { get; } = exitCode;
    internal string[] Arguments { get; } = arguments;
}

internal sealed class FreestandingQemuSession : IAsyncDisposable
{
    private const string SerialFile = "serial.log";
    private const string FrameFile = "screen.png";
    private const byte InputAckPrefix = 0x1e;
    private const int StartupLogLimit = 64 * 1024;
    internal const int MaximumSerialEvidenceBytes = 256 * 1024;
    private const int MaximumExpectedLineBytes = 4096;
    private const int MaximumSerialSearchBytes = 1024 * 1024;
    private const int SerialReadSize = 4096;
    private const int MaximumMouseStep = 127;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan SerialExpectationTimeout = TimeSpan.FromSeconds(15);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly Process process;
    private readonly string workspace;
    private readonly Task<string> standardError;
    private readonly Task<int> processExit;
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private int disposed;
    private long nextRequest;
    private int mouseX = FreestandingVisualLayout.ScreenWidth / 2;
    private int mouseY = FreestandingVisualLayout.ScreenHeight / 2;

    private FreestandingQemuSession(Process process, string workspace, FreestandingDiskImage? storage)
    {
        this.process = process;
        this.workspace = workspace;
        standardError = process.StandardError.ReadToEndAsync();
        processExit = WaitForExitAndReleaseStorageAsync(process, storage);
    }

    internal static async Task<FreestandingQemuSession> StartAsync(string executable, string image, string workspace,
        CancellationToken token, string? storageImagePath = null, bool waitForGraphics = true)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new FileNotFoundException("Provide the full path of a trusted QEMU executable.", executable);

        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetFullPath(workspace),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // QMP and serial are host-side file handles. Only opted-in projects attach a disk.
        string[] arguments =
        [
            "-machine", "pc,accel=tcg", "-m", "32M", "-smp", "1", "-no-user-config", "-nodefaults",
            "-device", FreestandingBootPreview.ReferenceDisplayDevice, "-display", "none", "-nic", "none", "-monitor", "none",
            "-rtc", "base=localtime,clock=host",
            "-qmp", "stdio", "-serial", $"file:{SerialFile}", "-no-reboot", "-kernel", Path.GetFullPath(image),
        ];
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        FreestandingDiskImage? storage = FreestandingDiskImage.Prepare(storageImagePath);
        Process? emulator = null;
        FreestandingQemuSession session;
        try
        {
            storage?.AppendQemuArguments(startInfo.ArgumentList);
            token.ThrowIfCancellationRequested();
            emulator = Process.Start(startInfo) ?? throw new IOException("QEMU did not start.");
            session = new FreestandingQemuSession(emulator, startInfo.WorkingDirectory, storage);
        }
        catch
        {
            try
            {
                if (emulator is not null)
                {
                    using (emulator)
                    {
                        StopProcess(emulator);
                        await emulator.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                storage?.Dispose();
            }
            throw;
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(StartupTimeout);
        try
        {
            await session.ConnectAsync(storage?.ImagePath, startup.Token).ConfigureAwait(false);
            if (waitForGraphics)
                await session.WaitForGraphicsAsync(startup.Token).ConfigureAwait(false);
            return session;
        }
        catch (Exception exception) when (!waitForGraphics && !token.IsCancellationRequested && !session.IsRunning &&
            exception is IOException or InvalidOperationException or OperationCanceledException or TimeoutException)
        {
            try
            {
                int code = await session.Exit.ConfigureAwait(false);
                throw new FreestandingQemuStartupExitException(session.ProcessId, session.StartTimeUtc, session.ExitTimeUtc,
                    code, session.LaunchArguments, exception);
            }
            finally { await session.DisposeAsync().ConfigureAwait(false); }
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            if (waitForGraphics)
                throw new IOException("QEMU did not start the ArcticC framebuffer in time.", exception);
            throw new TimeoutException("QEMU did not open its diagnostic session in time.", exception);
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal Task<byte[]> CaptureAsync(CancellationToken token) => UseAsync(async oneOperation =>
    {
        await ExecuteAsync("screendump", new { filename = FrameFile, format = "png" }, oneOperation).ConfigureAwait(false);
        byte[] image = await File.ReadAllBytesAsync(Path.Combine(workspace, FrameFile), oneOperation).ConfigureAwait(false);
        if (!IsFrame(image))
            throw new IOException("QEMU returned an unexpected framebuffer PNG.");
        return image;
    }, token);

    internal Task ClickAsync(int x, int y, CancellationToken token, bool rightButton = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, FreestandingVisualLayout.ScreenWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, FreestandingVisualLayout.ScreenHeight);
        string button = rightButton ? "right" : "left";
        byte pressAck = rightButton ? (byte)'Q' : (byte)'P';
        byte releaseAck = rightButton ? (byte)'U' : (byte)'R';
        return UseAsync(async oneOperation =>
        {
            while (mouseX != x || mouseY != y)
            {
                int dx = Math.Clamp(x - mouseX, -MaximumMouseStep, MaximumMouseStep);
                int dy = Math.Clamp(y - mouseY, -MaximumMouseStep, MaximumMouseStep);
                object[] movement =
                [
                    new { type = "rel", data = new { axis = "x", value = dx } },
                    new { type = "rel", data = new { axis = "y", value = dy } },
                ];
                long offset = SerialOffset;
                await ExecuteAsync("input-send-event", new { events = movement }, oneOperation).ConfigureAwait(false);
                mouseX += dx;
                mouseY += dy;
                await WaitForInputAckAsync(offset, (byte)'M', oneOperation).ConfigureAwait(false);
            }

            long pressOffset = SerialOffset;
            await ExecuteAsync("input-send-event", new { events = new[] { ButtonEvent(button, down: true) } }, oneOperation)
                .ConfigureAwait(false);
            try
            {
                await WaitForInputAckAsync(pressOffset, pressAck, oneOperation).ConfigureAwait(false);
            }
            finally
            {
                // Release even if a slow handler exhausted the input deadline.
                await ExecuteAsync("input-send-event", new { events = new[] { ButtonEvent(button, down: false) } }, lifetime.Token)
                    .ConfigureAwait(false);
            }
            await WaitForInputAckAsync(pressOffset, releaseAck, oneOperation).ConfigureAwait(false);
            return true;
        }, token);
    }

    internal Task KeyAsync(string key, CancellationToken token)
    {
        key = StripKeyModifiers(key, out bool control, out bool modifierShift);
        (string code, bool shift, bool altGr) = TranslateKey(key);
        control |= key == "ControlC";
        shift |= modifierShift;
        var events = new List<object>(6);
        if (control)
            events.Add(KeyEvent("ctrl", true));
        if (altGr)
            events.Add(KeyEvent("alt_r", true));
        if (shift)
            events.Add(KeyEvent("shift", true));
        events.Add(KeyEvent(code, true));
        events.Add(KeyEvent(code, false));
        if (shift)
            events.Add(KeyEvent("shift", false));
        if (altGr)
            events.Add(KeyEvent("alt_r", false));
        if (control)
            events.Add(KeyEvent("ctrl", false));
        return UseAsync(async oneOperation =>
        {
            long offset = SerialOffset;
            await ExecuteAsync("input-send-event", new { events }, oneOperation).ConfigureAwait(false);
            await WaitForInputAckAsync(offset, (byte)'K', oneOperation).ConfigureAwait(false);
            return true;
        }, token);
    }

    internal bool IsRunning => !process.HasExited;

    internal int ProcessId => process.Id;
    internal DateTimeOffset StartTimeUtc => process.StartTime.ToUniversalTime();
    internal DateTimeOffset ExitTimeUtc => process.ExitTime.ToUniversalTime();
    internal string[] LaunchArguments => process.StartInfo.ArgumentList.ToArray();

    internal Task<int> Exit => processExit;

    internal long SerialOffset => new FileInfo(Path.Combine(workspace, SerialFile)).Length;

    internal Task<long> WaitForSerialLineAsync(string expectedLine, long offset, CancellationToken token) =>
        WaitForSerialLineAsync(workspace, expectedLine, offset, processExit, token);

    internal Task<FreestandingSerialEvidence> ReadSerialEvidenceAsync(CancellationToken token) =>
        ReadSerialEvidenceAsync(workspace, token);

    internal static async Task<FreestandingSerialEvidence> ReadSerialEvidenceAsync(string workspace, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileStream serial;
        try { serial = OpenSerial(workspace); }
        catch (FileNotFoundException) { return new([], false); }

        await using (serial.ConfigureAwait(false))
        {
            long snapshotLength = serial.Length;
            var prefix = new byte[(int)Math.Min(snapshotLength, MaximumSerialEvidenceBytes)];
            await serial.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
            return new(prefix, snapshotLength > prefix.Length);
        }
    }

    internal Task<int> QuitAsync(CancellationToken token) => UseAsync(async oneOperation =>
    {
        if (!process.HasExited)
            await ExecuteAsync("quit", null, oneOperation, allowClosingMonitor: true).ConfigureAwait(false);
        // The lifetime task releases the storage lease before completing.
        return await processExit.WaitAsync(oneOperation).ConfigureAwait(false);
    }, token);

    internal static bool IsSupportedKey(string key)
    {
        key = StripKeyModifiers(key, out _, out _);
        return ControlKey(key) is not null ||
            key.Length == 1 && (key[0] is >= ' ' and <= '~' || SlovenianBaseKey(key[0]) is not null);
    }

    private static string StripKeyModifiers(string key, out bool control, out bool shift)
    {
        control = key.StartsWith("Ctrl+", StringComparison.Ordinal);
        if (control)
            key = key[5..];
        shift = key.StartsWith("Shift+", StringComparison.Ordinal);
        return shift ? key[6..] : key;
    }

    private static string? ControlKey(string key) => key switch
    {
        "ControlC" => "c",
        "Backspace" => "backspace",
        "Tab" => "tab",
        "Enter" => "ret",
        "Escape" => "esc",
        "ArrowLeft" => "left",
        "ArrowRight" => "right",
        "ArrowUp" => "up",
        "ArrowDown" => "down",
        "PageUp" => "pgup",
        "PageDown" => "pgdn",
        "Home" => "home",
        "End" => "end",
        "Delete" => "delete",
        "F2" => "f2",
        "F3" => "f3",
        "F4" => "f4",
        "F5" => "f5",
        "F7" => "f7",
        "F10" => "f10",
        _ => null,
    };

    private static (string Code, bool Shift, bool AltGr) TranslateKey(string key)
    {
        if (ControlKey(key) is { } control)
            return (control, false, false);
        if (key.Length == 1 && SlovenianBaseKey(key[0]) is { } baseKey)
            return (baseKey, char.IsUpper(key[0]), true);
        if (key.Length != 1 || key[0] is < ' ' or > '~')
            throw new ArgumentException("Unsupported preview key.", nameof(key));

        char character = key[0];
        const string shiftedKeys = "~!@#$%^&*()_+{}|:\"<>?";
        const string unshiftedKeys = "\u00601234567890-=[]\\;',./";
        int shifted = shiftedKeys.IndexOf(character);
        bool shift = char.IsAsciiLetterUpper(character) || shifted >= 0;
        character = shifted >= 0 ? unshiftedKeys[shifted] : char.ToLowerInvariant(character);
        string code = character switch
        {
            ' ' => "spc",
            '-' => "minus",
            '=' => "equal",
            '[' => "bracket_left",
            ']' => "bracket_right",
            '\\' => "backslash",
            ';' => "semicolon",
            '\'' => "apostrophe",
            '\u0060' => "grave_accent",
            ',' => "comma",
            '.' => "dot",
            '/' => "slash",
            _ => character.ToString(),
        };
        return (code, shift, false);
    }

    private static string? SlovenianBaseKey(char letter) => letter switch
    {
        'Č' or 'č' => "c",
        'Š' or 'š' => "s",
        'Ž' or 'ž' => "z",
        _ => null,
    };

    private static object KeyEvent(string code, bool down) =>
        new { type = "key", data = new { down, key = new { type = "qcode", data = code } } };

    private static object ButtonEvent(string button, bool down) => new { type = "btn", data = new { button, down } };

    private static FileStream OpenSerial(string workspace) => new(Path.Combine(workspace, SerialFile), FileMode.Open,
        FileAccess.Read, FileShare.ReadWrite, SerialReadSize, useAsync: true);

    internal static async Task<long> WaitForSerialLineAsync(string workspace, string expectedLine, long offset,
        Task<int> guestExit, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrEmpty(expectedLine);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (expectedLine.Length > MaximumExpectedLineBytes || expectedLine.AsSpan().ContainsAny('\r', '\n', (char)InputAckPrefix))
            throw new ArgumentException("Supply one complete guest serial line without protocol or newline characters.", nameof(expectedLine));
        byte[] expected = StrictUtf8.GetBytes(expectedLine);
        if (expected.Length > MaximumExpectedLineBytes)
            throw new ArgumentException("The expected guest serial line is too long.", nameof(expectedLine));

        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(SerialExpectationTimeout);
        await using FileStream serial = OpenSerial(workspace);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, serial.Length);
        // Recover the boundary before the checkpoint. A suffix of a line already in progress is never a match.
        serial.Position = Math.Max(0, offset - MaximumExpectedLineBytes * 3);
        var matcher = new SerialLineMatcher(expected, offset, serial.Position == 0);
        var buffer = new byte[SerialReadSize];
        long limit = checked(offset + MaximumSerialSearchBytes);
        try
        {
            while (serial.Position < limit)
            {
                long start = serial.Position;
                int count = await serial.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, limit - start)),
                    deadline.Token).ConfigureAwait(false);
                for (int i = 0; i < count; i++)
                {
                    if (matcher.Append(buffer[i], start + i))
                        return start + i + 1;
                }
                if (count != 0)
                    continue;

                if (guestExit.IsCompleted)
                    throw new IOException($"QEMU exited ({await guestExit.ConfigureAwait(false)}) before the guest serial line '{expectedLine}'.");
                await Task.Delay(20, deadline.Token).ConfigureAwait(false);
            }
            throw new IOException($"The guest serial search exceeded {MaximumSerialSearchBytes} bytes before finding '{expectedLine}'.");
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new IOException($"The guest did not report the serial line '{expectedLine}' within {SerialExpectationTimeout.TotalSeconds} seconds.",
                exception);
        }
    }

    private sealed class SerialLineMatcher(byte[] expected, long offset, bool atBoundary)
    {
        private bool atBoundary = atBoundary;
        private bool matches = true;
        private int lineLength;
        private long lineStart = -1;
        private long pendingAck = -1;

        internal bool Append(byte value, long position)
        {
            if (pendingAck >= 0)
            {
                long prefix = pendingAck;
                pendingAck = -1;
                if (value is (byte)'M' or (byte)'P' or (byte)'R' or (byte)'K' or (byte)'Q' or (byte)'U')
                    return false;
                AppendText(InputAckPrefix, prefix);
            }
            if (value == InputAckPrefix)
            {
                pendingAck = position;
                return false;
            }
            return AppendText(value, position);
        }

        private bool AppendText(byte value, long position)
        {
            if (value == '\n')
            {
                bool found = atBoundary && lineStart >= offset && matches &&
                    (lineLength == expected.Length || lineLength == expected.Length + 1);
                lineLength = 0;
                lineStart = -1;
                matches = atBoundary = true;
                return found;
            }

            if (lineStart < 0)
                lineStart = position;
            int index = lineLength++;
            matches &= index < expected.Length ? value == expected[index] :
                index == expected.Length && value == '\r';
            return false;
        }
    }

    private async Task WaitForInputAckAsync(long offset, byte acknowledgment, CancellationToken token)
    {
        using var serial = new FileStream(Path.Combine(workspace, SerialFile), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite, bufferSize: 512, useAsync: true);
        serial.Position = offset;
        var buffer = new byte[512];
        bool prefix = false;
        while (true)
        {
            int count = await serial.ReadAsync(buffer, token).ConfigureAwait(false);
            for (int index = 0; index < count; index++)
            {
                byte value = buffer[index];
                if (prefix && value == acknowledgment)
                    return;
                prefix = value == InputAckPrefix;
            }
            if (count != 0)
                continue;
            if (process.HasExited)
                throw new IOException("QEMU closed before acknowledging the input.");
            await Task.Delay(8, token).ConfigureAwait(false);
        }
    }

    private static bool IsFrame(ReadOnlySpan<byte> image) =>
        image.Length >= 24 && image[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
        image[12..16].SequenceEqual("IHDR"u8) &&
        BinaryPrimitives.ReadInt32BigEndian(image[16..20]) == FreestandingVisualLayout.ScreenWidth &&
        BinaryPrimitives.ReadInt32BigEndian(image[20..24]) == FreestandingVisualLayout.ScreenHeight;

    internal static bool HasExpectedBlockDevices(JsonElement devices, string? expectedImage)
    {
        if (devices.ValueKind != JsonValueKind.Array)
            return false;

        int count = devices.GetArrayLength();
        return expectedImage is null ? count == 0 :
            count == 1 && FreestandingDiskImage.MatchesQemuAttachment(devices[0], expectedImage);
    }

    private async Task ConnectAsync(string? expectedImage, CancellationToken token)
    {
        using JsonDocument hello = await ReadMessageAsync(token).ConfigureAwait(false);
        if (!hello.RootElement.TryGetProperty("QMP", out _))
            throw new IOException("QEMU did not open its QMP monitor.");

        await ExecuteAsync("qmp_capabilities", null, token).ConfigureAwait(false);
        JsonElement devices = await ExecuteAsync("query-block", null, token).ConfigureAwait(false);
        if (!HasExpectedBlockDevices(devices, expectedImage))
            throw new IOException(expectedImage is null ? "QEMU reported an unexpected block device." :
                "QEMU did not report exactly the configured ArcticFS storage image.");
    }

    internal enum GraphicsStartupStatus { Pending, Ready, Unavailable }

    internal static GraphicsStartupStatus ReadGraphicsStartupStatus(ReadOnlySpan<byte> output)
    {
        while (output.IndexOf((byte)'\n') is int newline && newline >= 0)
        {
            ReadOnlySpan<byte> line = output[..newline];
            if (line.Length > 0 && line[^1] == (byte)'\r')
                line = line[..^1];

            if (line.SequenceEqual("GUI ready"u8))
                return GraphicsStartupStatus.Ready;
            if (line.SequenceEqual("GUI unavailable"u8))
                return GraphicsStartupStatus.Unavailable;

            output = output[(newline + 1)..];
        }
        return GraphicsStartupStatus.Pending;
    }

    private async Task WaitForGraphicsAsync(CancellationToken token)
    {
        string path = Path.Combine(workspace, SerialFile);
        var output = new byte[StartupLogLimit];
        int length = 0;
        FileStream? serial = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (serial is null && File.Exists(path))
                    serial = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SerialReadSize, useAsync: true);

                int read = serial is null ? 0 : await serial.ReadAsync(
                    output.AsMemory(length, Math.Min(SerialReadSize, output.Length - length)), token).ConfigureAwait(false);
                if (read > 0)
                {
                    length += read;
                    GraphicsStartupStatus status = ReadGraphicsStartupStatus(output.AsSpan(0, length));
                    if (status == GraphicsStartupStatus.Ready)
                        return;
                    if (status == GraphicsStartupStatus.Unavailable)
                        throw new IOException("The ArcticC guest reports that VGA graphics are unavailable.");
                    if (length == output.Length)
                        throw new IOException("The ArcticC guest produced too much output before starting its framebuffer.");
                    continue;
                }

                if (process.HasExited)
                    throw new IOException($"QEMU closed before the ArcticC framebuffer started. {(await standardError.ConfigureAwait(false)).Trim()}");
                await Task.Delay(25, token).ConfigureAwait(false);
            }
        }
        finally
        {
            if (serial is not null)
                await serial.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> UseAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken token)
    {
        await operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            token.ThrowIfCancellationRequested();
            // Once an operation starts, finish its entire key or click before accepting
            // another request, even when the browser cancels its own HTTP request.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(OperationTimeout);
            try
            {
                return await action(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!lifetime.IsCancellationRequested)
            {
                throw new IOException("The framebuffer operation did not complete in time.", exception);
            }
        }
        finally
        {
            operations.Release();
        }
    }

    private async Task<JsonElement> ExecuteAsync(string command, object? arguments, CancellationToken token,
        bool allowClosingMonitor = false)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(CommandTimeout);
        long id = ++nextRequest;
        string request = arguments is null ? JsonSerializer.Serialize(new { execute = command, id }) :
            JsonSerializer.Serialize(new { execute = command, arguments, id });
        JsonElement reply;
        bool requestSent = false;
        try
        {
            await process.StandardInput.WriteLineAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            requestSent = true;
            reply = await ReadReplyAsync(id, timeout.Token).ConfigureAwait(false);
        }
        catch (EndOfStreamException) when (allowClosingMonitor)
        {
            // Some supported QEMU versions close the monitor before flushing the quit reply.
            return default;
        }
        catch (IOException) when (allowClosingMonitor && !requestSent && process.HasExited)
        {
            return default;
        }
        catch (OperationCanceledException exception) when (!lifetime.IsCancellationRequested)
        {
            StopProcess();
            throw new IOException($"The QEMU monitor did not reply to {command}.", exception);
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            StopProcess();
            throw new IOException($"The QEMU monitor disconnected while processing {command}.", exception);
        }
        if (!reply.TryGetProperty("return", out JsonElement result))
            throw new IOException($"QEMU rejected {command}. {reply.GetRawText()}");
        return result;
    }

    private async Task<JsonElement> ReadReplyAsync(long id, CancellationToken token)
    {
        while (true)
        {
            using JsonDocument message = await ReadMessageAsync(token).ConfigureAwait(false);
            JsonElement reply = message.RootElement;
            if (reply.TryGetProperty("event", out _))
                continue;
            if (!reply.TryGetProperty("id", out JsonElement replyId) || !replyId.TryGetInt64(out long value) || id != value)
                throw new IOException("QEMU sent a response for an unexpected monitor request.");
            return reply.Clone();
        }
    }

    private async Task<JsonDocument> ReadMessageAsync(CancellationToken token)
    {
        string? line = await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
        if (line is null)
            throw new EndOfStreamException("QEMU closed its QMP monitor.");
        return JsonDocument.Parse(line);
    }

    private void StopProcess() => StopProcess(process);

    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) when (process.HasExited) { }
    }

    private static async Task<int> WaitForExitAndReleaseStorageAsync(Process process, FreestandingDiskImage? storage)
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode;
        }
        finally
        {
            storage?.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        await lifetime.CancelAsync().ConfigureAwait(false);
        StopProcess();
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            await processExit.ConfigureAwait(false);
            await standardError.ConfigureAwait(false);
        }
        finally
        {
            process.Dispose();
            lifetime.Dispose();
            operations.Release();
        }
    }
}
