using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Tooling;

internal sealed record ExecutionLimits(int MemoryMiB = 256, int CpuSeconds = 10, int TimeoutSeconds = 30)
{
    internal long Bytes => MemoryMiB * 1024L * 1024;
    internal void Configure(ProcessStartInfo start)
    {
        // Leave headroom for JIT, thread stacks, native libraries and buffers.
        start.Environment["DOTNET_GCHeapHardLimit"] = (Bytes / 2).ToString("X", CultureInfo.InvariantCulture);
        start.Environment["DOTNET_PROCESSOR_COUNT"] = "2";
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        start.Environment["DOTNET_EnableWriteXorExecute"] = "1";
    }
}

// The child waits for its input frame. Attach limits BEFORE sending the frame
// so project parsing, import resolution and the program share one budget.
internal sealed class ExecutionBudget : IDisposable
{
    private readonly Process worker;
    private readonly ExecutionLimits limits;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly SafeFileHandle? job;
    private readonly Timer timer;
    private string? failure;
    private int sampling;
    internal string? Failure => Volatile.Read(ref failure);

    internal ExecutionBudget(Process worker, ExecutionLimits limits)
    {
        this.worker = worker;
        this.limits = limits;
        try
        {
            if (OperatingSystem.IsWindows())
                job = WindowsJob.Attach(worker, limits);
            else if (OperatingSystem.IsLinux() && Environment.Is64BitProcess)
                SetCpuTime(worker, limits.CpuSeconds);
            else
                throw new PlatformNotSupportedException("Safe runs require Windows or 64-bit Linux.");
            timer = new Timer(Check, null, 50, 50);
        }
        catch
        {
            Stop("Failed to apply process limits.");
            job?.Dispose();
            throw;
        }
    }

    private void Check(object? unused)
    {
        if (Interlocked.Exchange(ref sampling, 1) != 0)
            return;
        try
        {
            worker.Refresh();
            if (worker.HasExited) return;
            if (clock.Elapsed.TotalSeconds >= limits.TimeoutSeconds)
                Stop("Wall-clock time limit exceeded.");
            else if (worker.TotalProcessorTime.TotalSeconds >= limits.CpuSeconds)
                Stop("CPU time limit exceeded.");
            else if (worker.WorkingSet64 > limits.Bytes)
                Stop("Memory limit exceeded.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            try { if (!worker.HasExited) Stop("Could not monitor safe process."); }
            catch (InvalidOperationException) { }
        }
        finally { Volatile.Write(ref sampling, 0); }
    }

    internal void Stop(string reason)
    {
        if (Interlocked.CompareExchange(ref failure, reason, null) != null)
            return;
        try { if (!worker.HasExited) worker.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            try { worker.Kill(); }
            catch (Exception retry) when (retry is Win32Exception or InvalidOperationException) { }
        }
    }

    public void Dispose()
    {
        timer.DisposeAsync().AsTask().GetAwaiter().GetResult();
        job?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ResourceLimit { internal ulong Soft, Hard; }

    [DllImport("libc", EntryPoint = "prlimit", SetLastError = true)]
    private static extern int PrLimit(int pid, int resource, ref ResourceLimit value, nint previous);

    private static void SetCpuTime(Process process, int seconds)
    {
        // RLIMIT_CPU is cumulative CPU time across threads, in seconds.
        // Leave a one-second margin for the supervisor to report the reason.
        ulong limit = (ulong)seconds + 1;
        var cpu = new ResourceLimit { Soft = limit, Hard = limit };
        if (PrLimit(process.Id, 0, ref cpu, 0) != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not set the CPU time limit.");
    }

    private static class WindowsJob
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal nuint MinWorkingSet, MaxWorkingSet;
            internal uint ActiveProcesses;
            internal nuint Affinity;
            internal uint Priority, Scheduling;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal ulong Reads, Writes, Other, ReadBytes, WriteBytes, OtherBytes;
            internal nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
        private static extern SafeFileHandle CreateJobObject(nint attributes, nint name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int type,
            ref ExtendedLimits limits, int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

        internal static SafeFileHandle Attach(Process worker, ExecutionLimits limits)
        {
            const uint processTime = 0x2, activeProcesses = 0x8, processMemory = 0x100, killOnClose = 0x2000;
            var settings = new ExtendedLimits
            {
                Basic = new()
                {
                    Flags = processTime | activeProcesses | processMemory | killOnClose,
                    ActiveProcesses = 1,
                    ProcessTime = TimeSpan.FromSeconds(limits.CpuSeconds + 1).Ticks
                },
                ProcessMemory = (nuint)limits.Bytes
            };
            var handle = CreateJobObject(0, 0);
            if (handle.IsInvalid ||
                !SetInformationJobObject(handle, 9, ref settings, Marshal.SizeOf<ExtendedLimits>()) ||
                !AssignProcessToJobObject(handle, worker.SafeHandle))
            {
                int code = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(code, $"Cannot apply Windows job limits (error {code}).");
            }
            return handle;
        }
    }
}
