using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Ide;

internal sealed class FreestandingKernelDebugTransport : IAsyncDisposable
{
    private const string QemuCharacterDevice = "arcticc-kernel-debug";
    private const string QemuPipePrefix = "arcticc-kernel-";
    private const string WorkerPipePrefix = "ArcticC.KernelGdb.";
    private const int NameDigits = 32;
    private const int ConnectionTimeout = 5_000;
    private const int ForwardBufferSize = 2_048;
    private const PipeOptions PrivatePipeOptions = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly string workerPipeName = WorkerPipePrefix + RandomNumberGenerator.GetHexString(NameDigits);
    private readonly NamedPipeClientStream qemuPipe;
    private readonly NamedPipeServerStream workerPipe;
    private readonly CancellationTokenSource lifetime = new();
    private readonly string qemuPipeName;
    private Task? connection;
    private Task? relay;
    private Func<CancellationToken, Task>? wakeQemu;
    private bool disposed;

    internal FreestandingKernelDebugTransport()
    {
        string executable = Environment.ProcessPath ??
            throw new InvalidOperationException("IDE ni mogel poiskati programa za zasebno povezavo z GDB.");
        if (string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            executable = Path.ChangeExtension(typeof(FreestandingKernelDebugTransport).Assembly.Location, ".exe");
        GdbWorkingDirectory = Path.GetDirectoryName(executable) ??
            throw new InvalidOperationException("IDE ni mogel poiskati mape za zasebno povezavo z GDB.");
        // The native MinGW GDB launcher takes a narrow executable path. The .NET parent sets
        // the Unicode working directory, and the explicit relative path skips PATH lookup.
        GdbTarget = FormattableString.Invariant(
            $"| \"./{Path.GetFileName(executable)}\" --kernel-gdb-bridge {workerPipeName} {Environment.ProcessId}");

        qemuPipeName = QemuPipePrefix + RandomNumberGenerator.GetHexString(NameDigits);
        workerPipe = new NamedPipeServerStream(workerPipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PrivatePipeOptions);
        qemuPipe = new NamedPipeClientStream(".", qemuPipeName, PipeDirection.InOut, PrivatePipeOptions);
    }

    internal string GdbWorkingDirectory { get; }
    internal string GdbTarget { get; }
    internal Func<CancellationToken, Task>? WakeQemu
    {
        get => Volatile.Read(ref wakeQemu);
        set => Volatile.Write(ref wakeQemu, value);
    }

    internal void AppendQemuArguments(ICollection<string> arguments)
    {
        arguments.Add("-chardev");
        arguments.Add($"pipe,id={QemuCharacterDevice},path={qemuPipeName}");
        arguments.Add("-gdb");
        arguments.Add($"chardev:{QemuCharacterDevice}");
    }

    internal Task ConnectQemuAsync(Process qemu, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connection is not null)
            throw new InvalidOperationException("Zasebna povezava s QEMU je že vzpostavljena ali se vzpostavlja.");
        connection = ConnectQemuCoreAsync(qemu.Id, token);
        return connection;
    }

    private async Task ConnectQemuCoreAsync(int qemuProcessId, CancellationToken token)
    {
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        try
        {
            await qemuPipe.ConnectAsync(ConnectionTimeout, connect.Token).ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            throw new IOException("Zasebne povezave do razhroščevalnika QEMU ni bilo mogoče vzpostaviti.", exception);
        }

        VerifyServer(qemuPipe, qemuProcessId);
        relay = RelayAsync(lifetime.Token);
    }

    private async Task RelayAsync(CancellationToken token)
    {
        try
        {
            await workerPipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            using var forwarding = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task send = ForwardToQemuAsync(forwarding, token);
            Task receive = qemuPipe.CopyToAsync(workerPipe, forwarding.Token);
            await Task.WhenAny(send, receive).ConfigureAwait(false);
            await forwarding.CancelAsync().ConfigureAwait(false);
            await ObserveClosedAsync(send).ConfigureAwait(false);
            await ObserveClosedAsync(receive).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            workerPipe.Dispose();
            qemuPipe.Dispose();
        }
    }

    private async Task ForwardToQemuAsync(CancellationTokenSource forwarding, CancellationToken lifetimeToken)
    {
        byte[] buffer = new byte[ForwardBufferSize];
        CancellationToken token = forwarding.Token;
        int count;
        while ((count = await workerPipe.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            ValueTask write = qemuPipe.WriteAsync(buffer.AsMemory(0, count), token);
            if (WakeQemu is { } wake)
            {
                // QEMU polls Win32 named pipes only when its main loop wakes. Issue the
                // write before waking the QMP wait handle. An overlapped write can stay
                // pending until QEMU reads it, so do not wait for completion first.
                try { await wake(lifetimeToken).ConfigureAwait(false); }
                catch
                {
                    await forwarding.CancelAsync().ConfigureAwait(false);
                    await ObserveClosedAsync(write.AsTask()).ConfigureAwait(false);
                    throw;
                }
            }
            await write.ConfigureAwait(false);
        }
    }

    internal static async Task<int> RunGdbWorkerAsync(string name, string owner)
    {
        if (!ValidWorkerPipe(name) || !int.TryParse(owner, NumberStyles.None, CultureInfo.InvariantCulture, out int processId) ||
            processId <= 0 || !Console.IsInputRedirected || !Console.IsOutputRedirected)
            return 2;

        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PrivatePipeOptions);
        using Stream input = Console.OpenStandardInput();
        using Stream output = Console.OpenStandardOutput();
        try
        {
            await pipe.ConnectAsync(ConnectionTimeout).ConfigureAwait(false);
            VerifyServer(pipe, processId);
            // GDB closes its inherited input pipe to end this worker. A closed named pipe also
            // ends the worker without waiting for GDB to send another byte.
            Task send = input.CopyToAsync(pipe);
            Task receive = pipe.CopyToAsync(output);
            await (await Task.WhenAny(send, receive).ConfigureAwait(false)).ConfigureAwait(false);
            return 0;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        await lifetime.CancelAsync().ConfigureAwait(false);
        workerPipe.Dispose();
        qemuPipe.Dispose();
        await ObserveClosedAsync(connection).ConfigureAwait(false);
        await ObserveClosedAsync(relay).ConfigureAwait(false);
        lifetime.Dispose();
    }

    private static async Task ObserveClosedAsync(Task? task)
    {
        if (task is null)
            return;
        try { await task.ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException or ObjectDisposedException
            or UnauthorizedAccessException) { }
    }

    private static bool ValidWorkerPipe(string name) =>
        name.Length == WorkerPipePrefix.Length + NameDigits && name.StartsWith(WorkerPipePrefix, StringComparison.Ordinal) &&
        name.AsSpan(WorkerPipePrefix.Length).IndexOfAnyExcept("0123456789ABCDEF") < 0;

    private static void VerifyServer(NamedPipeClientStream pipe, int expectedProcessId)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint processId) || processId != expectedProcessId)
            throw new IOException("Zasebna povezava pripada nepričakovanemu procesu.");
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
}
