using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ArcticC.Compiler;

namespace ArcticC.Ide;

internal static class FreestandingDisplayMonitor
{
    private const int WindowStyleIndex = -16;
    private const uint PopupWindow = 0x80000000;
    private const uint CaptionedWindow = 0x00c00000;
    private const uint NearestMonitor = 2;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ResizeSettleTime = TimeSpan.FromMilliseconds(250);

    internal static Size FitMode(Size requested)
    {
        const int maximumWidth = 2560;
        const int maximumHeight = 1600;
        if (requested.Width < FreestandingVisualLayout.ScreenWidth ||
            requested.Height < FreestandingVisualLayout.ScreenHeight)
            return Size.Empty;

        double scale = Math.Min(1, Math.Min((double)maximumWidth / requested.Width, (double)maximumHeight / requested.Height));
        int width = (int)Math.Round(requested.Width * scale) & ~7;
        int height = (int)Math.Round(requested.Height * scale);
        return width >= FreestandingVisualLayout.ScreenWidth && height >= FreestandingVisualLayout.ScreenHeight
            ? new Size(width, height)
            : Size.Empty;
    }

    internal static async Task TrackAsync(Process process, Size initialMode, Task guiReady, CancellationToken token)
    {
        try
        {
            await guiReady.WaitAsync(token).ConfigureAwait(false);
            Stream serial = process.StandardInput.BaseStream;
            using var timer = new PeriodicTimer(PollInterval);
            Size lastRequested = initialMode;
            Size candidate = Size.Empty;
            long candidateSince = 0;
            int processId = process.Id;
            nint window = 0;

            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false) && !process.HasExited)
            {
                if (window == 0 || GetWindowThreadProcessId(window, out uint owner) == 0 || owner != processId)
                {
                    process.Refresh();
                    window = process.MainWindowHandle;
                }

                Size target = FitMode(ReadTargetSize(window));
                if (target != candidate)
                {
                    candidate = target;
                    candidateSince = Stopwatch.GetTimestamp();
                    continue;
                }

                // QEMU may resize the window as it presents a new guest surface.
                // Wait for transient sizes to settle and ignore the mode already sent.
                if (candidate.IsEmpty || candidate == lastRequested || Stopwatch.GetElapsedTime(candidateSince) < ResizeSettleTime)
                    continue;

                // ASCII hex survives the Windows QEMU serial frontend's CR filtering.
                byte[] command = Encoding.ASCII.GetBytes(FormattableString.Invariant($"\u001eV{candidate.Width:X4}{candidate.Height:X4}"));
                await serial.WriteAsync(command, token).ConfigureAwait(false);
                await serial.FlushAsync(token).ConfigureAwait(false);
                lastRequested = candidate;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) when (token.IsCancellationRequested || process.HasExited) { }
    }

    private static Size ReadTargetSize(nint window)
    {
        if (window == 0 || IsIconic(window) || !GetClientRect(window, out NativeRect client))
            return Size.Empty;

        uint style = GetWindowLong(window, WindowStyleIndex);
        if ((style & PopupWindow) != 0 && (style & CaptionedWindow) == 0)
        {
            // SDL fullscreen creates a borderless popup. Follow its current monitor
            // even while the window manager is adjusting the fullscreen bounds.
            nint monitor = MonitorFromWindow(window, NearestMonitor);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor != 0 && GetMonitorInfo(monitor, ref info))
                return info.Monitor.PixelSize;
        }

        return client.PixelSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Size PixelSize => new(Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out NativeRect rectangle);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern uint GetWindowLong(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
