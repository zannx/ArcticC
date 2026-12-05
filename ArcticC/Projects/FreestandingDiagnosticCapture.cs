using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArcticC.Projects;

internal sealed class FreestandingDiagnosticSerial
{
    private const int MaximumWireLine = 2048;
    private const int MaximumLogs = 512;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private int consumed;
    private readonly List<FreestandingDiagnosticLog> logs = [];

    internal IReadOnlyList<FreestandingDiagnosticLog> Logs => logs;
    internal FreestandingDiagnosticFault? Fault { get; private set; }
    internal bool GuestReady { get; private set; }

    internal void Observe(ReadOnlySpan<byte> prefix, IProgress<FreestandingDiagnosticLog>? progress = null)
    {
        while (consumed < prefix.Length)
        {
            ReadOnlySpan<byte> unread = prefix[consumed..];
            int newline = unread.IndexOf((byte)'\n');
            if (newline < 0)
                return;
            consumed += newline + 1;
            ReadOnlySpan<byte> line = unread[..newline];
            if (line.EndsWith("\r"u8))
                line = line[..^1];
            if (line.SequenceEqual("GUI ready"u8))
                GuestReady = true;
            else if (line.Length <= MaximumWireLine)
                ParseDiagnosticLine(line, progress);
        }
    }

    private void ParseDiagnosticLine(ReadOnlySpan<byte> line, IProgress<FreestandingDiagnosticLog>? progress)
    {
        if (Fault is null && line.StartsWith("ACFAULT1 "u8))
        {
            string[] fields = Encoding.ASCII.GetString(line).Split(' ');
            if (fields.Length == 6 &&
                int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int vector) && vector is >= 0 and <= 31 &&
                ParseWord(fields[2], out uint error) && ParseWord(fields[3], out uint ip) &&
                ParseWord(fields[4], out uint sp) && ParseWord(fields[5], out uint flags))
                Fault = new(vector, error, ip, sp, flags);
        }
        else if (logs.Count < MaximumLogs && line.StartsWith("ACLOG1 "u8))
        {
            string[] fields = Encoding.ASCII.GetString(line).Split(' ');
            if (fields.Length != 5 || !uint.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint ticks) ||
                !TryLevel(fields[2], out FreestandingDiagnosticLevel level) || !TryText(fields[3], out string category) ||
                !TryText(fields[4], out string message))
                return;
            var log = new FreestandingDiagnosticLog(ticks, level, category, message);
            logs.Add(log);
            progress?.Report(log);
        }
    }

    private static bool ParseWord(string text, out uint value)
    {
        value = 0;
        return text.Length == 8 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryLevel(string text, out FreestandingDiagnosticLevel level)
    {
        switch (text)
        {
            case "INFO": level = FreestandingDiagnosticLevel.Info; return true;
            case "WARN": level = FreestandingDiagnosticLevel.Warn; return true;
            case "ERROR": level = FreestandingDiagnosticLevel.Error; return true;
            default: level = default; return false;
        }
    }

    private static bool TryText(string text, out string decoded)
    {
        decoded = string.Empty;
        if (text == "-")
            return true;
        if (text.Length == 0 || !text.All(char.IsAsciiHexDigit) || (text.Length & 1) != 0)
            return false;
        try { decoded = StrictUtf8.GetString(Convert.FromHexString(text)); return true; }
        catch (DecoderFallbackException) { return false; }
    }
}

internal static class FreestandingDiagnosticCapture
{
    private static readonly TimeSpan ObservationTime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReadInterval = TimeSpan.FromMilliseconds(50);

    internal static async Task<FreestandingDiagnosticReport> RunAsync(string root, string reportDirectory,
        IProgress<FreestandingDiagnosticLog>? progress, CancellationToken token)
    {
        string qemu = FreestandingBootPreview.FindQemu();
        using var scratch = new DiagnosticWorkspace();
        FreestandingDebugPreview build = await Task.Run(() =>
            FreestandingProjectImage.BuildDebugPreview(root, scratch.Path, token), token).ConfigureAwait(false);
        using var image = new FileStream(build.ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(image)), build.ImageSha256, StringComparison.Ordinal))
            throw new IOException("Zagonska slika se je po gradnji spremenila.");

        EnsureNoOtherEmulator();
        var serial = new FreestandingDiagnosticSerial();
        FreestandingDiagnosticOutcome outcome;
        string detail;
        int? pid = null, exitCode = null;
        DateTimeOffset? started = null, exited = null;
        string[]? arguments = null;
        FreestandingQemuSession? guest = null;
        try
        {
            guest = await FreestandingQemuSession.StartAsync(qemu, build.ImagePath, scratch.Path, token,
                waitForGraphics: false).ConfigureAwait(false);
            pid = guest.ProcessId;
            started = guest.StartTimeUtc;
            arguments = guest.LaunchArguments;
            (outcome, detail) = await ObserveAsync(guest, serial, progress, token).ConfigureAwait(false);
        }
        catch (FreestandingQemuStartupExitException exception)
        {
            outcome = FreestandingDiagnosticOutcome.EmulatorExited;
            detail = exception.Message;
            pid = exception.ProcessId;
            started = exception.StartTimeUtc;
            exited = exception.ExitTimeUtc;
            exitCode = exception.ExitCode;
            arguments = exception.Arguments;
        }
        catch (TimeoutException exception)
        {
            outcome = FreestandingDiagnosticOutcome.TimedOut;
            detail = exception.Message;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            outcome = FreestandingDiagnosticOutcome.Cancelled;
            detail = "Diagnostika je bila ustavljena.";
        }
        finally
        {
            if (guest is not null)
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    if (guest.IsRunning)
                        await guest.QuitAsync(stop.Token).ConfigureAwait(false);
                    exitCode = await guest.Exit.ConfigureAwait(false);
                    exited = guest.ExitTimeUtc;
                }
                catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException)
                {
                    // Disposal waits for the exact owned process and releases the evidence file.
                }
                finally
                {
                    await guest.DisposeAsync().ConfigureAwait(false);
                    exitCode ??= await guest.Exit.ConfigureAwait(false);
                }
            }
        }

        FreestandingSerialEvidence raw = await FreestandingQemuSession.ReadSerialEvidenceAsync(scratch.Path, CancellationToken.None)
            .ConfigureAwait(false);
        serial.Observe(raw.Bytes, progress);
        if (serial.Fault is { } fault && outcome != FreestandingDiagnosticOutcome.Cancelled)
        {
            outcome = FreestandingDiagnosticOutcome.GuestFault;
            detail = $"Jedro je sporočilo izjemo x86 {fault.Vector}.";
        }
        var evidence = new FreestandingDiagnosticEvidence(outcome, detail, serial.Logs,
            outcome == FreestandingDiagnosticOutcome.GuestFault ? serial.Fault : null, exitCode,
            ProcessId: pid, StartTimeUtc: started, ExitTimeUtc: exited, LaunchArguments: arguments,
            SerialTruncated: raw.Truncated, RawSerial: raw.Bytes);
        return await FreestandingDiagnosticReports.SaveAsync(reportDirectory, build, evidence, CancellationToken.None)
            .ConfigureAwait(false);
    }

    private static async Task<(FreestandingDiagnosticOutcome Outcome, string Detail)> ObserveAsync(FreestandingQemuSession guest,
        FreestandingDiagnosticSerial serial, IProgress<FreestandingDiagnosticLog>? progress, CancellationToken token)
    {
        long start = Stopwatch.GetTimestamp();
        using var ticks = new PeriodicTimer(ReadInterval);
        do
        {
            FreestandingSerialEvidence evidence = await guest.ReadSerialEvidenceAsync(token).ConfigureAwait(false);
            serial.Observe(evidence.Bytes, progress);
            if (serial.Fault is not null)
                return (FreestandingDiagnosticOutcome.GuestFault, "Jedro je sporočilo usodno izjemo.");
            if (guest.Exit.IsCompleted)
                return (FreestandingDiagnosticOutcome.EmulatorExited, $"QEMU se je končal s kodo {await guest.Exit.ConfigureAwait(false)}.");
            if (serial.GuestReady)
                return (FreestandingDiagnosticOutcome.GuestReady, "Jedro je potrdilo pripravljen grafični vmesnik.");
        }
        while (Stopwatch.GetElapsedTime(start) < ObservationTime && await ticks.WaitForNextTickAsync(token).ConfigureAwait(false));

        return (FreestandingDiagnosticOutcome.TimedOut, $"Gost v {ObservationTime.TotalSeconds:0} sekundah ni sporočil stanja.");
    }

    private static void EnsureNoOtherEmulator()
    {
        Process[] processes = Process.GetProcesses();
        try
        {
            if (processes.Any(process => process.ProcessName.StartsWith("qemu-system-", StringComparison.OrdinalIgnoreCase) ||
                process.ProcessName.StartsWith("qemu-kvm", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Pred diagnostiko končaj drugo sejo QEMU.");
        }
        finally
        {
            foreach (Process process in processes)
                process.Dispose();
        }
    }

    private sealed class DiagnosticWorkspace : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("arcticc-diagnostics-");
        internal string Path => directory.FullName;
        public void Dispose() => FreestandingBootPreview.DeleteWorkspace(directory);
    }
}
