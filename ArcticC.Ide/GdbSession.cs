using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcticC.Ide;

internal sealed record GdbStop(string Reason, string? SourcePath, int? Line, bool Exited, string? ExitCode = null,
    string? Function = null);

internal sealed class GdbSession : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly HashSet<string> GeneralRegisters = new(StringComparer.Ordinal)
    {
        "rax", "rbx", "rcx", "rdx", "rsi", "rdi", "rbp", "rsp", "rip",
        "r8", "r9", "r10", "r11", "r12", "r13", "r14", "r15",
        "eax", "ebx", "ecx", "edx", "esi", "edi", "ebp", "esp", "eip",
        "eflags", "cs", "ss", "ds", "es", "fs", "gs",
    };

    private readonly Process _process;
    private readonly NamedPipeServerStream? _terminal;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _commandGate = new(1);
    private readonly SemaphoreSlim _inputGate = new(1);
    private readonly object _stateGate = new();
    private readonly TaskCompletionSource _terminalConnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _protocolReader;
    private readonly Task _errorReader;
    private readonly Task _terminalReader;
    private TaskCompletionSource<GdbStop>? _activeRun;
    private PendingCommand? _activeCommand;
    private Exception? _protocolFailure;
    private string? _lastError;
    private int _nextToken;
    private int _disposed;

    private GdbSession(Process process, NamedPipeServerStream? terminal)
    {
        _process = process;
        _terminal = terminal;
        _terminalReader = terminal is null ? Task.CompletedTask : ReadTerminalAsync(terminal, _lifetime.Token);
        _errorReader = ReadErrorAsync(_lifetime.Token);
        _protocolReader = ReadProtocolAsync(_lifetime.Token);
    }

    internal event Action<string>? OutputReceived;
    internal bool HasLocalTerminal => _terminal is not null;

    internal static async Task<GdbSession> StartAsync(
        string executablePath, string workingDirectory, CancellationToken cancellationToken, IReadOnlyList<string>? arguments = null,
        FreestandingKernelDebugTransport? kernelTransport = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native debugging in the ArcticC editor requires Windows.");

        var startInfo = new ProcessStartInfo(FindGdb())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = kernelTransport?.GdbWorkingDirectory ?? workingDirectory,
        };
        startInfo.ArgumentList.Add("--nx");
        startInfo.ArgumentList.Add("--quiet");
        startInfo.ArgumentList.Add("--interpreter=mi2");
        startInfo.ArgumentList.Add("-iex");
        startInfo.ArgumentList.Add("set auto-load off");
        string? pipeName = kernelTransport is null ? "ArcticC.GDB." + Guid.NewGuid().ToString("N") : null;
        CancellationToken ownerToken = cancellationToken;
        using var remoteStartup = kernelTransport is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ownerToken);
        if (remoteStartup is not null)
        {
            remoteStartup.CancelAfter(TimeSpan.FromSeconds(15));
            cancellationToken = remoteStartup.Token;
        }
        var terminal = pipeName is null ? null : new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start GDB.");
        }
        catch
        {
            terminal?.Dispose();
            throw;
        }

        var session = new GdbSession(process, terminal);
        try
        {
            await session.SendAsync("-gdb-set charset UTF-8", cancellationToken).ConfigureAwait(false);
            await session.SendAsync("-gdb-set pagination off", cancellationToken).ConfigureAwait(false);
            await session.SendAsync("-gdb-set confirm off", cancellationToken).ConfigureAwait(false);
            await session.SendAsync("-gdb-set mi-async on", cancellationToken).ConfigureAwait(false);
            await session.SendAsync("-gdb-set may-call-functions off", cancellationToken).ConfigureAwait(false);
            await session.SendAsync("-gdb-set print elements 128", cancellationToken).ConfigureAwait(false);
            // Windows GDB otherwise gives the inferior the same stdout stream as its MI protocol.
            if (pipeName is not null)
                await session.SendAsync("-inferior-tty-set " + GdbMi.Quote(@"\\.\pipe\" + pipeName), cancellationToken)
                    .ConfigureAwait(false);
            try
            {
                await session.SendAsync("-file-exec-and-symbols " + GdbMi.Quote(GdbPath(executablePath)), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (ShortExecutablePath(executablePath) is { } shortPath)
            {
                // Some Windows GDB builds open executable files using a narrow filesystem API.
                await session.SendAsync("-file-exec-and-symbols " + GdbMi.Quote(shortPath), cancellationToken)
                    .ConfigureAwait(false);
            }
            if (arguments is { Count: > 0 })
            {
                await session.SendAsync("-interpreter-exec console " + GdbMi.Quote("set args " + WindowsArguments(arguments)), cancellationToken)
                    .ConfigureAwait(false);
            }
            if (kernelTransport is not null)
            {
                await session.SendAsync("-gdb-set architecture i386", cancellationToken).ConfigureAwait(false);
                await session.SendAsync("-interpreter-exec console " + GdbMi.Quote("target remote " + kernelTransport.GdbTarget),
                    cancellationToken).ConfigureAwait(false);
            }
            return session;
        }
        catch (OperationCanceledException exception) when (remoteStartup?.IsCancellationRequested == true && !ownerToken.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw new TimeoutException("GDB se v 15 sekundah ni povezal z jedrom.", exception);
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string WindowsArguments(IReadOnlyList<string> arguments)
    {
        var commandLine = new StringBuilder();
        foreach (string argument in arguments)
        {
            if (argument.Contains('\r') || argument.Contains('\n') || argument.Contains('\0'))
                throw new ArgumentException("Argumenti za GDB ne morejo vsebovati preloma vrstice.", nameof(arguments));
            if (commandLine.Length != 0)
                commandLine.Append(' ');
            commandLine.Append('"');
            int backslashes = 0;
            foreach (char character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }
                // Windows command line parsing treats backslashes before a quote differently from the rest.
                commandLine.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes).Append(character);
                backslashes = 0;
            }
            commandLine.Append('\\', backslashes * 2).Append('"');
        }
        return commandLine.ToString();
    }

    internal async Task<int> SetBreakpointAsync(
        string sourcePath, int line, CancellationToken cancellationToken, bool temporary = false, bool hardware = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(line);
        string options = (temporary ? " -t" : "") + (hardware ? " -h" : "");
        var result = await SendAsync($"-break-insert{options} --source {GdbMi.Quote(GdbPath(sourcePath))} --line {line}",
            cancellationToken).ConfigureAwait(false);
        GdbMiFields? location = result.Fields.Tuple("bkpt");
        if (!int.TryParse(location?.Text("number"), out int breakpoint))
            throw new InvalidOperationException("GDB did not report a breakpoint number.");
        if (!temporary && int.TryParse(location?.Text("line"), out int resolvedLine) && resolvedLine != line)
        {
            await RemoveBreakpointAsync(breakpoint, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("V izbrani vrstici ni izvedljive kode.");
        }
        return breakpoint;
    }

    internal Task SetKernelEntryBreakpointAsync(CancellationToken cancellationToken) =>
        SendAsync("-break-insert -h -t boot_program", cancellationToken);

    internal Task RemoveBreakpointAsync(int breakpoint, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(breakpoint);
        return SendAsync($"-break-delete {breakpoint}", cancellationToken);
    }

    internal Task<GdbStop> RunAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("-exec-run", connectTerminal: true, cancellationToken);

    internal Task<GdbStop> ContinueAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("-exec-continue", connectTerminal: false, cancellationToken);

    internal Task<GdbStop> StepOverAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("-exec-next", connectTerminal: false, cancellationToken);

    internal Task<GdbStop> StepOutAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("-exec-finish", connectTerminal: false, cancellationToken);

    internal async Task<string> EvaluateAsync(string expression, CancellationToken cancellationToken)
    {
        var result = await SendAsync("-data-evaluate-expression " + GdbMi.Quote(expression), cancellationToken)
            .ConfigureAwait(false);
        return result.Fields.Text("value")
            ?? throw new InvalidOperationException("GDB did not report an expression value.");
    }

    internal async Task<byte[]> ReadMemoryAsync(ulong address, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 256);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(address, ulong.MaxValue - (ulong)(count - 1));
        var result = await SendAsync($"-data-read-memory-bytes 0x{address:x} {count}", cancellationToken)
            .ConfigureAwait(false);
        var bytes = new byte[count];
        int nextOffset = 0;
        foreach (var block in result.Fields.List("memory").OfType<GdbMiFields>())
        {
            if (block.Text("offset") is not { } offsetText || block.Text("contents") is not { } contents ||
                !offsetText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(offsetText.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int offset) ||
                offset != nextOffset || contents.Length / 2 > count - nextOffset ||
                Convert.FromHexString(contents, bytes.AsSpan(nextOffset), out _, out int bytesWritten) !=
                    System.Buffers.OperationStatus.Done)
                throw new InvalidOperationException("GDB did not return a contiguous memory range.");

            nextOffset += bytesWritten;
        }

        if (nextOffset == 0)
            throw new InvalidOperationException("No bytes were readable at this address.");

        return nextOffset == bytes.Length ? bytes : bytes[..nextOffset];
    }

    internal async Task<string> GetRegistersAsync(CancellationToken cancellationToken)
    {
        var result = await SendAsync("-data-list-register-names", cancellationToken).ConfigureAwait(false);
        var names = result.Fields.List("register-names");
        var indices = Enumerable.Range(0, names.Count)
            .Where(index => names[index] is string name && GeneralRegisters.Contains(name))
            .ToArray();
        if (indices.Length == 0)
            throw new InvalidOperationException("GDB did not report CPU registers for this architecture.");

        result = await SendAsync("-data-list-register-values x " + string.Join(" ", indices), cancellationToken)
            .ConfigureAwait(false);
        var lines = new StringBuilder();
        foreach (var register in result.Fields.List("register-values").OfType<GdbMiFields>())
        {
            if (int.TryParse(register.Text("number"), out int index) && index >= 0 && index < names.Count)
                lines.AppendLine($"{names[index],-7} {register.Text("value")}");
        }
        return lines.ToString();
    }

    internal async Task<string> GetStackAsync(CancellationToken cancellationToken)
    {
        var result = await SendAsync("-stack-list-frames 0 23", cancellationToken).ConfigureAwait(false);
        var lines = new StringBuilder();
        foreach (var frame in result.Fields.List("stack").OfType<GdbMiFields>())
        {
            string? file = frame.Text("fullname") ?? frame.Text("file");
            string? line = frame.Text("line");
            lines.Append($"#{frame.Text("level")}  {frame.Text("addr")}  {frame.Text("func")}");
            if (file is not null && line is not null)
                lines.Append($"  {file}:{line}");
            lines.AppendLine();
        }
        return lines.ToString();
    }

    internal async Task<string> GetDisassemblyAsync(CancellationToken cancellationToken)
    {
        var result = await SendAsync("-data-disassemble -s \"$pc\" -e \"$pc + 48\" -- 0", cancellationToken)
            .ConfigureAwait(false);
        var lines = new StringBuilder();
        foreach (var instruction in result.Fields.List("asm_insns").OfType<GdbMiFields>())
            lines.AppendLine($"{instruction.Text("address"),-19} {instruction.Text("inst")}");
        return lines.ToString();
    }

    internal async Task SendLineAsync(string line, CancellationToken cancellationToken)
    {
        NamedPipeServerStream terminal = _terminal ?? throw new InvalidOperationException("The GDB kernel target has no local terminal.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _terminalConnected.Task.WaitAsync(linked.Token).ConfigureAwait(false);
        await _inputGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            await terminal.WriteAsync(Utf8.GetBytes(line + "\r\n"), linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _inputGate.Release();
        }
    }

    private async Task<GdbStop> ExecuteAsync(string command, bool connectTerminal, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var completion = new TaskCompletionSource<GdbStop>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stateGate)
        {
            if (_activeRun is not null)
                throw new InvalidOperationException("GDB is already executing the program.");
            _activeRun = completion;
        }

        try
        {
            var result = await SendAsync(command, linked.Token).ConfigureAwait(false);
            if (result.Class != "running")
                throw new InvalidOperationException($"Unexpected GDB execution result: {result.Class}.");
            if (connectTerminal)
            {
                try
                {
                    await _terminalConnected.Task.WaitAsync(TimeSpan.FromSeconds(5), linked.Token).ConfigureAwait(false);
                }
                catch (TimeoutException exception)
                {
                    throw new InvalidOperationException("GDB could not open the Windows console for the program.", exception);
                }
            }
            GdbStop stop = await completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            if (stop.Exited)
                await _terminalReader.WaitAsync(linked.Token).ConfigureAwait(false);
            return stop;
        }
        finally
        {
            lock (_stateGate)
                _activeRun = null;
        }
    }

    private async Task<GdbMiRecord> SendAsync(string command, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _commandGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var pending = new PendingCommand(++_nextToken,
                new TaskCompletionSource<GdbMiRecord>(TaskCreationOptions.RunContinuationsAsynchronously));
            lock (_stateGate)
            {
                if (_protocolFailure is not null)
                    throw _protocolFailure;
                _activeCommand = pending;
            }

            StreamWriter input = _process.StandardInput;
            await input.WriteLineAsync((pending.Token.ToString(CultureInfo.InvariantCulture) + command).AsMemory(),
                linked.Token).ConfigureAwait(false);
            await input.FlushAsync(linked.Token).ConfigureAwait(false);
            GdbMiRecord result = await pending.Completion.Task.WaitAsync(TimeSpan.FromSeconds(20), linked.Token)
                .ConfigureAwait(false);
            if (result.Class == "error")
                throw new InvalidOperationException(result.Fields.Text("msg") ?? "GDB rejected the command.");
            return result;
        }
        finally
        {
            lock (_stateGate)
                _activeCommand = null;
            _commandGate.Release();
        }
    }

    private async Task ReadProtocolAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (line.Length > 0 && char.IsAsciiDigit(line[0]))
                {
                    int marker = 0;
                    while (marker < line.Length && char.IsAsciiDigit(line[marker]))
                        marker++;
                    if (marker == line.Length || line[marker] != '^')
                        continue;

                    GdbMiRecord result = GdbMi.ParseRecord(line);
                    lock (_stateGate)
                    {
                        if (_activeCommand is { } pending && result.Token == pending.Token)
                            pending.Completion.TrySetResult(result);
                    }
                }
                else if (line.StartsWith("*stopped", StringComparison.Ordinal))
                {
                    GdbMiFields fields = GdbMi.ParseRecord(line).Fields;
                    GdbMiFields? frame = fields.Tuple("frame");
                    string reason = fields.Text("reason") ?? "stopped";
                    var stop = new GdbStop(reason, frame?.Text("fullname") ?? frame?.Text("file"),
                        int.TryParse(frame?.Text("line"), out int number) ? number : null,
                        reason is "exited" or "exited-normally" or "exited-signalled", fields.Text("exit-code"), frame?.Text("func"));
                    lock (_stateGate)
                        _activeRun?.TrySetResult(stop);
                }
            }
            FailProtocol(new InvalidOperationException(Volatile.Read(ref _lastError) ?? "GDB closed the debugger connection."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FailProtocol(new InvalidOperationException("Could not read the GDB machine interface.", exception));
        }
    }

    private async Task ReadErrorAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                Volatile.Write(ref _lastError, line);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
            // Standard error is diagnostic-only.
        }
    }

    private async Task ReadTerminalAsync(NamedPipeServerStream terminal, CancellationToken cancellationToken)
    {
        try
        {
            await terminal.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            _terminalConnected.TrySetResult();
            using var reader = new StreamReader(terminal, Utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var buffer = new char[2048];
            int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                OutputReceived?.Invoke(new string(buffer, 0, count));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException exception)
        {
            if (!_terminalConnected.Task.IsCompleted)
                _terminalConnected.TrySetException(exception);
        }
    }

    private void FailProtocol(Exception exception)
    {
        lock (_stateGate)
        {
            _protocolFailure = exception;
            _activeCommand?.Completion.TrySetException(exception);
            _activeRun?.TrySetException(exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (_process.HasExited)
            {
            }
            catch (Win32Exception) when (_process.HasExited)
            {
            }

            await _process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(_protocolReader, _errorReader, _terminalReader).ConfigureAwait(false);
        }
        finally
        {
            _terminal?.Dispose();
            _process.Dispose();
            _lifetime.Dispose();
        }
    }

    private static string GdbPath(string path) => Path.GetFullPath(path).Replace('\\', '/');

    private static string? ShortExecutablePath(string path)
    {
        path = Path.GetFullPath(path);
        if (path.All(char.IsAscii))
            return null;

        uint capacity = GetShortPathName(path, null, 0);
        if (capacity == 0)
            return null;

        var buffer = new StringBuilder((int)capacity);
        uint length = GetShortPathName(path, buffer, capacity);
        string alias = buffer.ToString();
        return length > 0 && length < capacity && alias.All(char.IsAscii) ? alias.Replace('\\', '/') : null;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathName(string path, StringBuilder? alias, uint capacity);

    private static string FindGdb()
    {
        const string executableName = "gdb.exe";
        string? configured = Environment.GetEnvironmentVariable("ARCTICC_GDB");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
                return Path.GetFullPath(configured);
            throw new FileNotFoundException("ARCTICC_GDB must point to a trusted gdb.exe.", configured);
        }

        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            string location = Path.Combine(directory, executableName);
            if (File.Exists(location))
                return location;
        }

        string root = Path.GetPathRoot(Environment.SystemDirectory)!;
        foreach (string toolchain in new[] { "ucrt64", "mingw64" })
        {
            string location = Path.Combine(root, "msys64", toolchain, "bin", executableName);
            if (File.Exists(location))
                return location;
        }

        throw new FileNotFoundException("GDB was not found. Put gdb.exe on PATH or set ARCTICC_GDB to its full path.");
    }

    private sealed record PendingCommand(int Token, TaskCompletionSource<GdbMiRecord> Completion);
}
