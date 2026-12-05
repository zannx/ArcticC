using System.Buffers.Binary;
using System.Text.Json;

namespace ArcticC.Projects;

internal enum FreestandingQemuState { Running, Paused, Stopped, Unexpected }

// The IDE owns the child and its redirected streams. No socket or monitor is exposed.
internal sealed class FreestandingQemuControl(StreamReader output, StreamWriter input, string workspace)
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);
    private const int MaximumPngSize = 32 * 1024 * 1024;
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly string workspace = Path.GetFullPath(workspace);
    private bool initialized;
    private bool disconnected;
    private long nextRequest;

    internal Task<FreestandingQemuState> InitializeAsync(CancellationToken token, string? expectedImage = null) =>
        UseAsync("povezava QMP", async commandToken =>
        {
            if (initialized)
                throw new InvalidOperationException("Nadzor QEMU je že vzpostavljen.");
            using JsonDocument hello = await ReadMessageAsync(commandToken).ConfigureAwait(false);
            if (hello.RootElement.ValueKind != JsonValueKind.Object ||
                !hello.RootElement.TryGetProperty("QMP", out JsonElement greeting) || greeting.ValueKind != JsonValueKind.Object)
                throw ProtocolError("QEMU ni poslal uvodnega sporočila QMP.");
            await ExecuteAsync("qmp_capabilities", null, commandToken).ConfigureAwait(false);
            JsonElement devices = await ExecuteAsync("query-block", null, commandToken).ConfigureAwait(false);
            if (!FreestandingQemuSession.HasExpectedBlockDevices(devices, expectedImage))
                throw ProtocolError(expectedImage is null ? "QEMU je sporočil nepričakovano blokovno napravo." :
                    "QEMU ni potrdil izključno nastavljene slike ArcticFS.");
            FreestandingQemuState state = await QueryStateCoreAsync(commandToken).ConfigureAwait(false);
            initialized = true;
            return state;
        }, token, requireInitialization: false);

    internal Task<FreestandingQemuState> QueryStateAsync(CancellationToken token) =>
        UseAsync("preverjanje stanja", QueryStateCoreAsync, token);

    internal Task<FreestandingQemuState> PauseAsync(CancellationToken token) =>
        ChangeStateAsync("stop", FreestandingQemuState.Paused, token);

    internal Task<FreestandingQemuState> ResumeAsync(CancellationToken token) =>
        ChangeStateAsync("cont", FreestandingQemuState.Running, token);

    internal Task QuitAsync(CancellationToken token) => UseAsync("ustavitev QEMU", async commandToken =>
    {
        try { await ExecuteAsync("quit", null, commandToken).ConfigureAwait(false); }
        catch (EndOfStreamException) { }
        disconnected = true;
        return true;
    }, token);

    internal Task<byte[]> CaptureAsync(CancellationToken token) => UseAsync("zajem zaslona", async commandToken =>
    {
        string file = $"screen-{Guid.NewGuid():N}.png";
        string path = Path.Combine(workspace, file);
        try
        {
            await ExecuteAsync("screendump", new { filename = file, format = "png" }, commandToken).ConfigureAwait(false);
            using var png = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
            if (png.Length is < 57 or > MaximumPngSize)
                throw new IOException("QEMU je vrnil neveljavno velikost posnetka PNG.");
            var bytes = new byte[(int)png.Length];
            await png.ReadExactlyAsync(bytes, commandToken).ConfigureAwait(false);
            if (!IsCompletePng(bytes))
                throw new IOException("QEMU je vrnil neveljaven posnetek PNG.");
            return bytes;
        }
        finally
        {
            // A timed-out screendump can still be writing. The owner removes the workspace after child exit.
            try { File.Delete(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }, token);

    private Task<FreestandingQemuState> ChangeStateAsync(string command, FreestandingQemuState expected,
        CancellationToken token) => UseAsync(command, async commandToken =>
    {
        await ExecuteAsync(command, null, commandToken).ConfigureAwait(false);
        FreestandingQemuState confirmed = await QueryStateCoreAsync(commandToken).ConfigureAwait(false);
        if (confirmed != expected)
            throw new IOException($"QEMU ukaza {command} ni potrdil s pričakovanim stanjem.");
        return confirmed;
    }, token);

    private async Task<FreestandingQemuState> QueryStateCoreAsync(CancellationToken token)
    {
        JsonElement status = await ExecuteAsync("query-status", null, token).ConfigureAwait(false);
        if (status.ValueKind != JsonValueKind.Object ||
            !status.TryGetProperty("status", out JsonElement state) || state.ValueKind != JsonValueKind.String ||
            !status.TryGetProperty("running", out JsonElement running) || running.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw ProtocolError("QEMU ni sporočil veljavnega stanja.");

        return (state.GetString(), running.GetBoolean()) switch
        {
            ("running", true) => FreestandingQemuState.Running,
            ("paused" or "prelaunch" or "debug" or "suspended", false) => FreestandingQemuState.Paused,
            ("shutdown", false) => FreestandingQemuState.Stopped,
            _ => FreestandingQemuState.Unexpected,
        };
    }

    private async Task<T> UseAsync<T>(string operation, Func<CancellationToken, Task<T>> action,
        CancellationToken token, bool requireInitialization = true)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(CommandTimeout);
        bool acquired = false;
        try
        {
            await operations.WaitAsync(timeout.Token).ConfigureAwait(false);
            acquired = true;
            if (disconnected)
                throw new IOException("Povezava za nadzor QEMU je zaprta.");
            if (requireInitialization && !initialized)
                throw new InvalidOperationException("Nadzor QEMU še ni vzpostavljen.");
            return await action(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            // An interrupted stream read/write cannot be reused for a different request.
            if (acquired)
                disconnected = true;
            if (token.IsCancellationRequested)
                throw;
            throw new TimeoutException($"QEMU ni pravočasno odgovoril ({operation}).", exception);
        }
        catch (JsonException exception)
        {
            throw ProtocolError("QEMU je poslal neveljaven odgovor JSON.", exception);
        }
        finally
        {
            if (acquired)
                operations.Release();
        }
    }

    private async Task<JsonElement> ExecuteAsync(string command, object? arguments, CancellationToken token)
    {
        long id = ++nextRequest;
        string request = arguments is null ? JsonSerializer.Serialize(new { execute = command, id }) :
            JsonSerializer.Serialize(new { execute = command, arguments, id });
        try
        {
            await input.WriteLineAsync(request.AsMemory(), token).ConfigureAwait(false);
            await input.FlushAsync(token).ConfigureAwait(false);
        }
        catch (IOException)
        {
            disconnected = true;
            throw;
        }
        while (true)
        {
            using JsonDocument message = await ReadMessageAsync(token).ConfigureAwait(false);
            JsonElement response = message.RootElement;
            if (response.ValueKind != JsonValueKind.Object)
                throw ProtocolError("QEMU je poslal neveljavno sporočilo QMP.");
            if (response.TryGetProperty("event", out JsonElement notification) && notification.ValueKind == JsonValueKind.String)
                continue;
            if (!response.TryGetProperty("id", out JsonElement responseId) || responseId.ValueKind != JsonValueKind.Number ||
                !responseId.TryGetInt64(out long value) || id != value)
                throw ProtocolError("QEMU je odgovoril z napačnim identifikatorjem zahteve.");

            if (response.TryGetProperty("error", out JsonElement error))
            {
                string text = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("desc", out JsonElement description) &&
                    description.ValueKind == JsonValueKind.String ? description.GetString()! : error.GetRawText();
                throw new IOException($"QEMU je zavrnil {command}. {text}");
            }
            if (!response.TryGetProperty("return", out JsonElement result))
                throw ProtocolError("QEMU je poslal odgovor brez rezultata.");
            return result.Clone();
        }
    }

    private async Task<JsonDocument> ReadMessageAsync(CancellationToken token)
    {
        string? line;
        try { line = await output.ReadLineAsync(token).ConfigureAwait(false); }
        catch (IOException)
        {
            disconnected = true;
            throw;
        }
        if (line is null)
        {
            disconnected = true;
            throw new EndOfStreamException("QEMU je zaprl nadzorni kanal.");
        }
        return JsonDocument.Parse(line);
    }

    private IOException ProtocolError(string message, Exception? inner = null)
    {
        disconnected = true;
        return new IOException(message, inner);
    }

    private static bool IsCompletePng(ReadOnlySpan<byte> bytes)
    {
        if (bytes[0] != 137 || !bytes[1..8].SequenceEqual("PNG\r\n\u001a\n"u8))
            return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) != 13 || !bytes[12..16].SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]) is 0 or > 8192 ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]) is 0 or > 8192)
            return false;

        bool hasData = false;
        for (int offset = 33; bytes.Length - offset >= 12;)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
            if (size > bytes.Length - offset - 12)
                return false;
            ReadOnlySpan<byte> type = bytes.Slice(offset + 4, 4);
            int next = offset + 12 + (int)size;
            if (type.SequenceEqual("IEND"u8))
                return hasData && size == 0 && next == bytes.Length;
            if (type.SequenceEqual("IDAT"u8) && size != 0)
                hasData = true;
            offset = next;
        }
        return false;
    }
}
