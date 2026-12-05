using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingBootTimelineTests
{
    private const string ImageHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void SeparatesBuildAndQmpEvidenceFromGuestSerialObservations()
    {
        var clock = new TestClock();
        var timeline = new FreestandingBootTimeline(clock);

        Assert.True(timeline.RecordBuildStarted());
        clock.Advance(100);
        Assert.True(timeline.RecordBuildCompleted("preview.bin", ImageHash));
        clock.Advance(40);
        Assert.True(timeline.RecordProcessStarted(46));
        clock.Advance(30);
        Assert.True(timeline.RecordQmpRunning());
        clock.Advance(20);
        Assert.True(timeline.ObserveSerialLine("GUI boot screen"));
        clock.Advance(10);
        Assert.True(timeline.ObserveSerialLine("ACAPP install ready"));
        clock.Advance(700);
        Assert.True(timeline.ObserveSerialLine("GUI ready"));

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        Assert.True(snapshot.Ready);
        Assert.Null(snapshot.Failure);
        Assert.Equal(ImageHash.ToUpperInvariant(), snapshot.ImageSha256);
        Assert.Collection(snapshot.Entries,
            entry => AssertEntry(entry, FreestandingBootEventKind.BuildStarted, FreestandingBootEventSource.Host, 0),
            entry =>
            {
                AssertEntry(entry, FreestandingBootEventKind.BuildCompleted, FreestandingBootEventSource.Host, 100);
                Assert.Contains("preview.bin", entry.Evidence);
                Assert.Contains(ImageHash.ToUpperInvariant(), entry.Evidence);
            },
            entry =>
            {
                AssertEntry(entry, FreestandingBootEventKind.ProcessStarted, FreestandingBootEventSource.Host, 140);
                Assert.Contains("PID 46", entry.Evidence);
            },
            entry => AssertEntry(entry, FreestandingBootEventKind.QmpRunning, FreestandingBootEventSource.Qmp, 170),
            entry => AssertEntry(entry, FreestandingBootEventKind.GuestBootScreen, FreestandingBootEventSource.GuestSerial, 190),
            entry => AssertEntry(entry, FreestandingBootEventKind.GuestPackageInstallReady, FreestandingBootEventSource.GuestSerial, 200),
            entry =>
            {
                AssertEntry(entry, FreestandingBootEventKind.GuestReady, FreestandingBootEventSource.GuestSerial, 900);
                Assert.Equal("GUI ready", entry.Evidence);
            });
    }

    [Fact]
    public async Task RecordsQmpConfirmationEvenWhenTheSerialLineArrivesFirst()
    {
        var timeline = new FreestandingBootTimeline();
        Start(timeline);

        Assert.True(await Task.Run(() => timeline.ObserveSerialLine("GUI ready")));
        FreestandingBootTimelineSnapshot ready = timeline.Snapshot();
        Assert.True(await Task.Run(timeline.RecordQmpRunning));

        Assert.True(ready.Ready);
        Assert.Equal(FreestandingBootEventKind.GuestReady, ready.Entries[^1].Kind);
        Assert.Equal(FreestandingBootEventKind.QmpRunning, timeline.Snapshot().Entries[^1].Kind);
        Assert.False(timeline.RecordQmpRunning());
        Assert.False(timeline.ObserveSerialLine("GUI ready"));
        Assert.False(timeline.RecordReadyTimeout(TimeSpan.FromSeconds(10)));
        Assert.False(timeline.RecordExitBeforeReady(1));
    }

    [Fact]
    public async Task CachesAConcurrentSerialMilestoneOnlyOnce()
    {
        var timeline = new FreestandingBootTimeline();
        Start(timeline);

        bool[] recorded = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => timeline.ObserveSerialLine("GUI boot screen"))));

        Assert.Single(recorded, value => value);
        Assert.Single(timeline.Snapshot().Entries, entry => entry.Kind == FreestandingBootEventKind.GuestBootScreen);
    }

    [Theory]
    [InlineData("Prefix GUI ready")]
    [InlineData("GUI Ready")]
    [InlineData("GUI ready ")]
    [InlineData("GUI ready\r\n")]
    [InlineData("GUI display: 1024x768")]
    public void OnlyAnExactSerialMarkerConfirmsReadiness(string line)
    {
        var timeline = new FreestandingBootTimeline();
        Assert.False(timeline.ObserveSerialLine("GUI ready"));
        Start(timeline);

        Assert.False(timeline.ObserveSerialLine(line));
        Assert.False(timeline.Snapshot().Ready);
        Assert.Null(timeline.Snapshot().Failure);
    }

    [Fact]
    public void ExposesMissingReadyTimeoutAndDiscardsALateReadyLine()
    {
        var clock = new TestClock();
        var timeline = new FreestandingBootTimeline(clock);
        Start(timeline);
        Assert.True(timeline.RecordQmpRunning());
        Assert.True(timeline.ObserveSerialLine("GUI boot screen"));
        clock.Advance(5000);

        Assert.True(timeline.RecordReadyTimeout(TimeSpan.FromSeconds(5)));
        Assert.False(timeline.ObserveSerialLine("GUI ready"));
        Assert.False(timeline.RecordExitBeforeReady(0));

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        FreestandingBootTimelineEntry entry = snapshot.Entries[^1];
        AssertEntry(entry, FreestandingBootEventKind.GuestReadyTimeout, FreestandingBootEventSource.Host, 5000);
        Assert.Contains("'GUI ready'", entry.Evidence);
        Assert.Contains("5 s", entry.Evidence);
        Assert.Equal(entry.Evidence, snapshot.Failure);
        Assert.False(snapshot.Ready);
    }

    [Fact]
    public void PreservesGuestEvidenceWhenGraphicsIsUnavailable()
    {
        var timeline = new FreestandingBootTimeline();
        Start(timeline);
        Assert.True(timeline.ObserveSerialLine("GUI unavailable"));
        Assert.False(timeline.RecordReadyTimeout(TimeSpan.FromSeconds(5)));
        Assert.False(timeline.RecordFailure("QEMU stopped"));

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        Assert.Equal(FreestandingBootEventKind.GuestDisplayUnavailable, snapshot.Entries[^1].Kind);
        Assert.Equal(FreestandingBootEventSource.GuestSerial, snapshot.Entries[^1].Source);
        Assert.Equal("GUI unavailable", snapshot.Failure);
        Assert.False(snapshot.Ready);
    }

    [Fact]
    public void AZeroExitCodeBeforeReadinessStillRecordsFailure()
    {
        var timeline = new FreestandingBootTimeline();
        Start(timeline);
        Assert.True(timeline.RecordExitBeforeReady(0));
        Assert.False(timeline.ObserveSerialLine("GUI ready"));

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        Assert.Equal(FreestandingBootEventKind.ExitBeforeReady, snapshot.Entries[^1].Kind);
        Assert.Contains("code 0", snapshot.Failure);
        Assert.False(snapshot.Ready);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProcessExitIsIndependentEvidence(bool ready)
    {
        var timeline = new FreestandingBootTimeline();
        Assert.False(timeline.RecordProcessExited(0));
        Start(timeline);
        Assert.True(ready ? timeline.ObserveSerialLine("GUI ready") : timeline.RecordExitBeforeReady(1));
        Assert.True(timeline.RecordProcessExited(ready ? 0 : 1));
        Assert.False(timeline.RecordProcessExited(5));
        Assert.False(timeline.RecordQmpRunning());

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        Assert.Equal(ready, snapshot.Ready);
        Assert.Equal(FreestandingBootEventKind.ProcessExited, snapshot.Entries[^1].Kind);
        Assert.Equal(FreestandingBootEventSource.Host, snapshot.Entries[^1].Source);
        Assert.Equal(ready ? FreestandingBootEventKind.GuestReady : FreestandingBootEventKind.ExitBeforeReady, snapshot.Entries[^2].Kind);
    }

    [Fact]
    public void FailingBeforeProcessStartCannotBeReplacedByALateHostOrSerialCallback()
    {
        var timeline = new FreestandingBootTimeline();
        Assert.False(timeline.RecordProcessStarted(46));
        Assert.True(timeline.RecordBuildStarted());
        Assert.True(timeline.RecordFailure("The compiler failed."));
        Assert.False(timeline.RecordBuildCompleted("preview.bin", ImageHash));
        Assert.False(timeline.RecordProcessStarted(46));
        Assert.False(timeline.RecordQmpRunning());
        Assert.False(timeline.ObserveSerialLine("GUI ready"));

        FreestandingBootTimelineSnapshot snapshot = timeline.Snapshot();
        Assert.Null(snapshot.ImageSha256);
        Assert.Equal("The compiler failed.", snapshot.Failure);
        Assert.Equal(2, snapshot.Entries.Count);
    }

    private static void Start(FreestandingBootTimeline timeline)
    {
        Assert.True(timeline.RecordBuildStarted());
        Assert.True(timeline.RecordBuildCompleted("preview.bin", ImageHash));
        Assert.True(timeline.RecordProcessStarted(46));
    }

    private static void AssertEntry(FreestandingBootTimelineEntry entry, FreestandingBootEventKind kind,
        FreestandingBootEventSource source, int milliseconds)
    {
        Assert.Equal(kind, entry.Kind);
        Assert.Equal(source, entry.Source);
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), entry.HostElapsed);
    }

    private sealed class TestClock : TimeProvider
    {
        private long timestamp;

        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => timestamp;

        internal void Advance(int milliseconds) => timestamp += milliseconds;
    }
}
