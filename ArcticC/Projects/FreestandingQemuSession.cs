using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal sealed class FreestandingQemuSession : IAsyncDisposable
{
    private const string SerialFile = "serial.log";
    private const string FrameFile = "screen.png";
    private const byte InputAckPrefix = 0x1e;
    private const int StartupLogLimit = 64 * 1024;
    private const int MaximumMouseStep = 127;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(12);

    private readonly Process process;
    private readonly string workspace;
    private readonly Task<string> standardError;
    private readonly Task processExit;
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
        CancellationToken token, string? storageImagePath = null)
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
            "-machine", "pc,accel=tcg", "-m", "32M", "-no-user-config", "-nodefaults",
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
            await session.ConnectAsync(startup.Token).ConfigureAwait(false);
            await session.WaitForGraphicsAsync(startup.Token).ConfigureAwait(false);
            return session;
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw new IOException("QEMU did not start the ArcticC framebuffer in time.", exception);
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
                long offset = SerialLength();
                await ExecuteAsync("input-send-event", new { events = movement }, oneOperation).ConfigureAwait(false);
                mouseX += dx;
                mouseY += dy;
                await WaitForInputAckAsync(offset, (byte)'M', oneOperation).ConfigureAwait(false);
            }

            long pressOffset = SerialLength();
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
        (string code, bool shift, bool altGr) = TranslateKey(key);
        bool control = key == "ControlC";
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
            long offset = SerialLength();
            await ExecuteAsync("input-send-event", new { events }, oneOperation).ConfigureAwait(false);
            await WaitForInputAckAsync(offset, (byte)'K', oneOperation).ConfigureAwait(false);
            return true;
        }, token);
    }

    internal bool IsRunning => !process.HasExited;

    internal static bool IsSupportedKey(string key) =>
        ControlKey(key) is not null ||
        key.Length == 1 && (key[0] is >= ' ' and <= '~' || SlovenianBaseKey(key[0]) is not null);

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

    private long SerialLength() => new FileInfo(Path.Combine(workspace, SerialFile)).Length;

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

    private async Task ConnectAsync(CancellationToken token)
    {
        using JsonDocument hello = await ReadMessageAsync(token).ConfigureAwait(false);
        if (!hello.RootElement.TryGetProperty("QMP", out _))
            throw new IOException("QEMU did not open its QMP monitor.");

        await ExecuteAsync("qmp_capabilities", null, token).ConfigureAwait(false);
        JsonElement devices = await ExecuteAsync("query-block", null, token).ConfigureAwait(false);
        if (devices.ValueKind != JsonValueKind.Array || devices.GetArrayLength() != 0)
            throw new IOException("QEMU reported an attached disk.");
    }

    private async Task WaitForGraphicsAsync(CancellationToken token)
    {
        string path = Path.Combine(workspace, SerialFile);
        var output = new StringBuilder();
        byte[] bytes = new byte[4096];
        FileStream? serial = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (serial is null && File.Exists(path))
                    serial = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bytes.Length, useAsync: true);

                int read = serial is null ? 0 : await serial.ReadAsync(bytes, token).ConfigureAwait(false);
                if (read > 0)
                {
                    output.Append(Encoding.ASCII.GetString(bytes, 0, read));
                    string guestLog = output.ToString();
                    if (guestLog.Split('\n').Any(line => line.TrimEnd('\r') == "GUI ready"))
                        return;
                    if (guestLog.Contains("GUI unavailable", StringComparison.Ordinal))
                        throw new IOException("The ArcticC guest reports that VGA graphics are unavailable.");
                    if (output.Length >= StartupLogLimit)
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

    private async Task<JsonElement> ExecuteAsync(string command, object? arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(CommandTimeout);
        long id = ++nextRequest;
        string request = arguments is null ? JsonSerializer.Serialize(new { execute = command, id }) :
            JsonSerializer.Serialize(new { execute = command, arguments, id });
        JsonElement reply;
        try
        {
            await process.StandardInput.WriteLineAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            reply = await ReadReplyAsync(id, timeout.Token).ConfigureAwait(false);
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
            throw new IOException("QEMU closed its QMP monitor.");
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

    private static async Task WaitForExitAndReleaseStorageAsync(Process process, FreestandingDiskImage? storage)
    {
        try { await process.WaitForExitAsync().ConfigureAwait(false); }
        finally { storage?.Dispose(); }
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
