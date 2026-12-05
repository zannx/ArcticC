namespace ArcticC.Projects;

internal enum FreestandingBootEventKind
{
    BuildStarted,
    BuildCompleted,
    ProcessStarted,
    QmpRunning,
    GuestBootScreen,
    GuestPackageInstallReady,
    GuestReady,
    GuestDisplayUnavailable,
    GuestReadyTimeout,
    ExitBeforeReady,
    ProcessExited,
    Failure,
}

internal enum FreestandingBootEventSource { Host, Qmp, GuestSerial }

internal sealed record FreestandingBootTimelineEntry(FreestandingBootEventKind Kind, FreestandingBootEventSource Source,
    TimeSpan HostElapsed, string Evidence);

internal sealed record FreestandingBootTimelineSnapshot(IReadOnlyList<FreestandingBootTimelineEntry> Entries,
    string? ImageSha256, bool Ready, string? Failure);

internal sealed class FreestandingBootTimeline(TimeProvider? timeProvider = null)
{
    private readonly object gate = new();
    private readonly List<FreestandingBootTimelineEntry> entries = [];
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly long start = (timeProvider ?? TimeProvider.System).GetTimestamp();
    private string? imageSha256;
    private string? failure;

    internal bool RecordBuildStarted() => RecordHostCheckpoint(FreestandingBootEventKind.BuildStarted,
        after: null, "The IDE started building the preview image.");

    internal bool RecordBuildCompleted(string imageName, string sha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
            throw new ArgumentException("Supply a SHA-256 digest in hexadecimal.", nameof(sha256));

        lock (gate)
        {
            if (failure is not null || !Has(FreestandingBootEventKind.BuildStarted) || Has(FreestandingBootEventKind.BuildCompleted))
                return false;
            imageSha256 = sha256.ToUpperInvariant();
            Append(FreestandingBootEventKind.BuildCompleted, FreestandingBootEventSource.Host, $"{imageName} · SHA-256 {imageSha256}");
            return true;
        }
    }

    internal bool RecordProcessStarted(int processId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);
        return RecordHostCheckpoint(FreestandingBootEventKind.ProcessStarted, FreestandingBootEventKind.BuildCompleted,
            FormattableString.Invariant($"The IDE started QEMU (PID {processId})."));
    }

    internal bool RecordQmpRunning()
    {
        lock (gate)
        {
            if (failure is not null || !Has(FreestandingBootEventKind.ProcessStarted) ||
                Has(FreestandingBootEventKind.QmpRunning) || Has(FreestandingBootEventKind.ProcessExited))
                return false;
            Append(FreestandingBootEventKind.QmpRunning, FreestandingBootEventSource.Qmp, "query-status returned running.");
            return true;
        }
    }

    internal bool ObserveSerialLine(string line)
    {
        FreestandingBootEventKind? kind = line switch
        {
            "GUI boot screen" => FreestandingBootEventKind.GuestBootScreen,
            "ACAPP install ready" => FreestandingBootEventKind.GuestPackageInstallReady,
            "GUI ready" => FreestandingBootEventKind.GuestReady,
            "GUI unavailable" => FreestandingBootEventKind.GuestDisplayUnavailable,
            _ => null,
        };
        if (kind is null)
            return false;

        lock (gate)
        {
            if (!WaitingForGuest() || Has(kind.Value) || Has(FreestandingBootEventKind.ProcessExited))
                return false;
            if (kind == FreestandingBootEventKind.GuestDisplayUnavailable)
                failure = line;
            Append(kind.Value, FreestandingBootEventSource.GuestSerial, line);
            return true;
        }
    }

    internal bool RecordReadyTimeout(TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        return RecordMissingReady(FreestandingBootEventKind.GuestReadyTimeout,
            FormattableString.Invariant($"The IDE did not receive 'GUI ready' within {timeout.TotalSeconds:0.###} s."));
    }

    internal bool RecordExitBeforeReady(int exitCode) => RecordMissingReady(FreestandingBootEventKind.ExitBeforeReady,
        FormattableString.Invariant($"QEMU exited with code {exitCode} before the IDE received 'GUI ready'."));

    internal bool RecordProcessExited(int exitCode)
    {
        lock (gate)
        {
            if (!Has(FreestandingBootEventKind.ProcessStarted) || Has(FreestandingBootEventKind.ProcessExited))
                return false;
            Append(FreestandingBootEventKind.ProcessExited, FreestandingBootEventSource.Host,
                FormattableString.Invariant($"The QEMU process exited with code {exitCode}."));
            return true;
        }
    }

    internal bool RecordFailure(string detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        lock (gate)
        {
            if (failure is not null)
                return false;
            failure = detail;
            Append(FreestandingBootEventKind.Failure, FreestandingBootEventSource.Host, detail);
            return true;
        }
    }

    internal FreestandingBootTimelineSnapshot Snapshot()
    {
        lock (gate)
        {
            return new(Array.AsReadOnly(entries.ToArray()), imageSha256, Has(FreestandingBootEventKind.GuestReady), failure);
        }
    }

    private bool RecordHostCheckpoint(FreestandingBootEventKind kind, FreestandingBootEventKind? after, string evidence)
    {
        lock (gate)
        {
            if (failure is not null || Has(kind) || after is { } prerequisite && !Has(prerequisite))
                return false;
            Append(kind, FreestandingBootEventSource.Host, evidence);
            return true;
        }
    }

    private bool RecordMissingReady(FreestandingBootEventKind kind, string evidence)
    {
        lock (gate)
        {
            if (!WaitingForGuest())
                return false;
            failure = evidence;
            Append(kind, FreestandingBootEventSource.Host, evidence);
            return true;
        }
    }

    // The following helpers require the gate to be held so clock sampling and row order agree.
    private bool WaitingForGuest() => failure is null && Has(FreestandingBootEventKind.ProcessStarted) &&
        !Has(FreestandingBootEventKind.GuestReady);

    private bool Has(FreestandingBootEventKind kind) => entries.Exists(entry => entry.Kind == kind);

    private void Append(FreestandingBootEventKind kind, FreestandingBootEventSource source, string evidence) =>
        entries.Add(new(kind, source, clock.GetElapsedTime(start), evidence));
}
