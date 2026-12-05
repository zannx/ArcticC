using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class PreviewSessionTests
{
    [Fact]
    public void StartsInPreparationAndRequiresStartingBeforeRunning()
    {
        var session = new PreviewSession("project", PreviewTarget.Qemu);

        Assert.Equal("project", session.Root);
        Assert.Equal(PreviewTarget.Qemu, session.Target);
        Assert.Equal(PreviewPhase.Preparing, session.Phase);
        Assert.True(session.IsActive);
        Assert.Null(session.Address);
        Assert.Null(session.Detail);

        Assert.False(session.TryUpdate(PreviewPhase.Running, "Too early"));
        Assert.Null(session.Detail);
        Assert.True(session.TryUpdate(PreviewPhase.Starting));
        Assert.True(session.TryUpdate(PreviewPhase.Running, "1024 × 768"));
        Assert.False(session.TryUpdate(PreviewPhase.Starting));
        Assert.Equal("1024 × 768", session.Detail);
    }

    [Theory]
    [InlineData(false, "http://127.0.0.1:8080/")]
    [InlineData(true, "https://localhost:7443/preview")]
    public void ARunningBrowserKeepsItsAddressWhileDetailChanges(bool systemBrowser, string url)
    {
        var session = new PreviewSession("project", systemBrowser ? PreviewTarget.SystemBrowser : PreviewTarget.HostedBrowser);
        var address = new Uri(url);

        Assert.False(session.TryUpdate(PreviewPhase.Preparing, address: address));
        Assert.True(session.TryUpdate(PreviewPhase.Starting));
        Assert.True(session.TryUpdate(PreviewPhase.Running, address: address));
        Assert.True(session.TryUpdate(PreviewPhase.Running, "Refreshed"));
        Assert.Equal(address, session.Address);
        Assert.Equal("Refreshed", session.Detail);

        Assert.True(session.TryUpdate(PreviewPhase.Stopping));
        Assert.Null(session.Address);
        Assert.True(session.IsActive);
        Assert.False(session.TryUpdate(PreviewPhase.Running, address: address));
        Assert.True(session.TryUpdate(PreviewPhase.Stopped));
        Assert.False(session.IsActive);
        Assert.Null(session.Address);
    }

    [Theory]
    [InlineData("relative/link")]
    [InlineData("file:///data/test.html")]
    [InlineData("ftp://localhost/file")]
    public void NonWebAddressesAreRejectedWithoutChangingTheState(string url)
    {
        var session = new PreviewSession("project", PreviewTarget.HostedBrowser);
        Assert.True(session.TryUpdate(PreviewPhase.Starting, "Waiting"));

        Assert.False(session.TryUpdate(PreviewPhase.Running, "Invalid", new Uri(url, UriKind.RelativeOrAbsolute)));
        Assert.Equal(PreviewPhase.Starting, session.Phase);
        Assert.Equal("Waiting", session.Detail);
        Assert.Null(session.Address);
    }

    [Fact]
    public void TheQemuWindowDoesNotPublishABrowserAddress()
    {
        var session = new PreviewSession("project", PreviewTarget.Qemu);
        Assert.True(session.TryUpdate(PreviewPhase.Starting));
        Assert.False(session.TryUpdate(PreviewPhase.Running, address: new Uri("http://localhost/")));
        Assert.True(session.TryUpdate(PreviewPhase.Running));
        Assert.Null(session.Address);
    }

    [Theory]
    [InlineData(nameof(PreviewTarget.HostedBrowser), false)]
    [InlineData(nameof(PreviewTarget.SystemBrowser), false)]
    [InlineData(nameof(PreviewTarget.Qemu), true)]
    public void OnlyARunningQemuSessionCanBePausedAndResumed(string target, bool canPause)
    {
        var session = new PreviewSession("project", Enum.Parse<PreviewTarget>(target));
        Assert.False(session.TryUpdate(PreviewPhase.Paused));
        Assert.True(session.TryUpdate(PreviewPhase.Starting));
        Assert.False(session.TryUpdate(PreviewPhase.Paused));
        Assert.True(session.TryUpdate(PreviewPhase.Running));
        Assert.Equal(canPause, session.TryUpdate(PreviewPhase.Paused));
        Assert.True(session.TryUpdate(PreviewPhase.Running));
        Assert.Equal(canPause, session.TryUpdate(PreviewPhase.Paused));
        Assert.True(session.TryUpdate(PreviewPhase.Stopping));
        Assert.False(session.TryUpdate(PreviewPhase.Paused));
        Assert.False(session.TryUpdate(PreviewPhase.Running));
        Assert.True(session.TryUpdate(PreviewPhase.Stopped));
    }

    [Fact]
    public void StopDuringPreparationRejectsLateStartupAndReadyNotifications()
    {
        var session = new PreviewSession("project", PreviewTarget.SystemBrowser);
        Assert.True(session.TryUpdate(PreviewPhase.Stopping, "Cancellation requested"));

        Assert.False(session.TryUpdate(PreviewPhase.Starting, "Late startup"));
        Assert.False(session.TryUpdate(PreviewPhase.Running, "Late ready", new Uri("http://localhost/")));
        Assert.Equal("Cancellation requested", session.Detail);
        Assert.True(session.TryUpdate(PreviewPhase.Stopped, "Cancelled"));
        Assert.False(session.TryUpdate(PreviewPhase.Stopped, "Late exit"));
        Assert.False(session.TryUpdate(PreviewPhase.Failed, "Late failure"));
        Assert.Equal("Cancelled", session.Detail);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void CancellingPreflightStopsWithoutStartingATransport()
    {
        var session = new PreviewSession("project", PreviewTarget.HostedBrowser);

        Assert.True(session.TryUpdate(PreviewPhase.Stopped, "Save cancelled"));
        Assert.False(session.IsActive);
        Assert.False(session.TryUpdate(PreviewPhase.Starting));
        Assert.Equal("Save cancelled", session.Detail);
        Assert.Null(session.Address);
    }

    [Fact]
    public void FailureDuringPreparationIsTerminal()
    {
        var session = new PreviewSession("project", PreviewTarget.Qemu);
        Assert.True(session.TryUpdate(PreviewPhase.Failed, "Build failed"));

        Assert.False(session.TryUpdate(PreviewPhase.Starting));
        Assert.False(session.TryUpdate(PreviewPhase.Failed, "Late error"));
        Assert.Equal(PreviewPhase.Failed, session.Phase);
        Assert.Equal("Build failed", session.Detail);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void ClosingThePreviewNormallyCompletesWithoutRequestingStop()
    {
        var session = new PreviewSession("project", PreviewTarget.Qemu);
        Assert.True(session.TryUpdate(PreviewPhase.Starting));
        Assert.True(session.TryUpdate(PreviewPhase.Running));

        Assert.True(session.TryUpdate(PreviewPhase.Stopped, "Closed"));
        Assert.Equal(PreviewPhase.Stopped, session.Phase);
        Assert.False(session.IsActive);
    }
}
