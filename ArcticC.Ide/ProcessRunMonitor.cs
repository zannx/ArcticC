using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Ide;

internal sealed record ProcessRunMeasurement(int ProcessId, TimeSpan Elapsed, TimeSpan? CpuTime, long? PeakWorkingSet);

internal sealed class ProcessRunMonitor : IAsyncDisposable
{
    private readonly SafeProcessHandle? handle;
    private readonly Action<ProcessRunMeasurement> completed;
    private readonly int processId;
    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly CancellationTokenSource stop = new();
    private readonly Task sampling;
    private TimeSpan? cpuTime;
    private long? peakWorkingSet;

    internal ProcessRunMonitor(Process process, Action<ProcessRunMeasurement> completed)
    {
        this.completed = completed;
        processId = process.Id;
        // Borrow the Run owner's handle, so sampling never refreshes its Process state or looks up a recycled PID.
        try { handle = process.SafeHandle; }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception) { }
        Sample();
        sampling = SampleUntilStoppedAsync(stop.Token);
    }

    private async Task SampleUntilStoppedAsync(CancellationToken token)
    {
        using var interval = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await interval.WaitForNextTickAsync(token).ConfigureAwait(false))
                Sample();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Sample()
    {
        if (handle is null)
            return;
        if (GetProcessTimes(handle, out _, out _, out long kernelTime, out long userTime))
            cpuTime = TimeSpan.FromTicks(kernelTime + userTime);
        if (K32GetProcessMemoryInfo(handle, out ProcessMemoryCounters memory, (uint)Marshal.SizeOf<ProcessMemoryCounters>()) && memory.PeakWorkingSet > 0)
        {
            peakWorkingSet = Math.Max(peakWorkingSet ?? 0, (long)memory.PeakWorkingSet);
        }
    }

    public async ValueTask DisposeAsync()
    {
        timer.Stop();
        await stop.CancelAsync().ConfigureAwait(false);
        await sampling.ConfigureAwait(false);
        stop.Dispose();
        Sample();
        completed(new ProcessRunMeasurement(processId, timer.Elapsed, cpuTime, peakWorkingSet));
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process, out ProcessMemoryCounters counters, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        internal uint Size;
        internal uint PageFaultCount;
        internal nuint PeakWorkingSet;
        internal nuint WorkingSet;
        internal nuint PeakPagedPool;
        internal nuint PagedPool;
        internal nuint PeakNonPagedPool;
        internal nuint NonPagedPool;
        internal nuint PageFile;
        internal nuint PeakPageFile;
    }
}
