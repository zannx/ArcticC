using System.Diagnostics;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private static readonly TimeSpan QemuStatusInterval = TimeSpan.FromMilliseconds(750);
    private readonly Button pauseQemuButton = ProjectDialogStyle.Button("Premor", icon: IdeIcon.Pause, width: 96);
    private readonly Button resumeQemuButton = ProjectDialogStyle.Button("Nadaljuj", icon: IdeIcon.Run, width: 106);
    private readonly Button captureQemuButton = ProjectDialogStyle.Button("Zajemi PNG", icon: IdeIcon.Capture, width: 123);
    private readonly TableLayoutPanel qemuPreviewActions = new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 4, RowCount = 1, Visible = false,
    };
    private readonly TextBox qemuBootTimelineView = new()
    {
        AccessibleName = "Časovnica zagona", ReadOnly = true, Dock = DockStyle.Fill,
        Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Visible = false,
        BackColor = ProjectDialogStyle.Surface, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 3, 0, 0),
    };
    private FreestandingBootTimeline? previewBootTimeline;
    private OwnedQemuPreview? ownedQemuPreview;
    private bool qemuControlsBusy;

    private sealed record OwnedQemuPreview(PreviewSession Session, FreestandingQemuControl Control,
        CancellationToken Token, CancellationToken IoToken);

    private Control CreateQemuPreviewActions()
    {
        Button[] buttons = [pauseQemuButton, resumeQemuButton, captureQemuButton];
        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = buttons[i];
            button.Margin = new Padding(0, 0, 6, 0);
            qemuPreviewActions.ColumnStyles.Add(new(SizeType.Absolute, button.Width + 6));
            qemuPreviewActions.Controls.Add(button, i, 0);
        }
        qemuPreviewActions.ColumnStyles.Add(new(SizeType.Percent, 100));
        shortcuts.SetToolTip(pauseQemuButton, "Ustavi izvajanje gosta, QEMU ostane odprt.");
        shortcuts.SetToolTip(resumeQemuButton, "Nadaljuj izvajanje gosta.");
        shortcuts.SetToolTip(captureQemuButton, "Shrani trenutni prikaz gosta kot sliko PNG.");
        pauseQemuButton.Click += async (_, _) => await ChangeQemuStateAsync(pause: true);
        resumeQemuButton.Click += async (_, _) => await ChangeQemuStateAsync(pause: false);
        captureQemuButton.Click += async (_, _) => await SaveQemuCaptureAsync();
        return qemuPreviewActions;
    }

    private void RefreshQemuPreviewControls()
    {
        bool qemu = previewSession?.Target == PreviewTarget.Qemu;
        previewBrowserActionsHeight.Height = qemu ? 0 : 31;
        previewQemuActionsHeight.Height = qemu ? 31 : 0;
        previewAddressRow.Visible = !qemu;
        qemuPreviewActions.Visible = qemuBootTimelineView.Visible = qemu;
        bool available = ownedQemuPreview is { Token.IsCancellationRequested: false } owner &&
            ReferenceEquals(previewSession, owner.Session) && !qemuControlsBusy;
        pauseQemuButton.Enabled = available && previewSession?.Phase == PreviewPhase.Running;
        resumeQemuButton.Enabled = available && previewSession?.Phase == PreviewPhase.Paused;
        captureQemuButton.Enabled = available && previewSession?.Phase is PreviewPhase.Running or PreviewPhase.Paused;
        if (previewSession is { } session)
            RefreshBootTimeline(session);
    }

    private void RefreshBootTimeline(PreviewSession session)
    {
        if (!ReferenceEquals(previewSession, session) || previewBootTimeline is not { } timeline)
            return;

        var rows = new List<string> { "Časovnica zagona · čas od začetka priprave v IDE-ju" };
        foreach (FreestandingBootTimelineEntry entry in timeline.Snapshot().Entries)
        {
            string source = entry.Source switch
            {
                FreestandingBootEventSource.Qmp => "QMP",
                FreestandingBootEventSource.GuestSerial => "serijski izpis gosta",
                _ => "gostitelj",
            };
            rows.Add(FormattableString.Invariant($"+{entry.HostElapsed.TotalMilliseconds:0.0} ms  ·  {source}  ·  {entry.Evidence}"));
        }
        string text = string.Join(Environment.NewLine, rows);
        if (string.Equals(qemuBootTimelineView.Text, text, StringComparison.Ordinal))
            return;
        qemuBootTimelineView.Text = text;
        if (!qemuBootTimelineView.Focused)
        {
            qemuBootTimelineView.SelectionStart = text.Length;
            qemuBootTimelineView.ScrollToCaret();
        }
    }

    private async Task ChangeQemuStateAsync(bool pause)
    {
        if (ownedQemuPreview is not { Token.IsCancellationRequested: false } owner || qemuControlsBusy ||
            owner.Session.Phase != (pause ? PreviewPhase.Running : PreviewPhase.Paused))
            return;

        qemuControlsBusy = true;
        RefreshQemuPreviewControls();
        try
        {
            FreestandingQemuState confirmed = await (pause
                ? owner.Control.PauseAsync(owner.IoToken)
                : owner.Control.ResumeAsync(owner.IoToken));
            ApplyQemuState(owner, confirmed);
        }
        catch (OperationCanceledException) when (owner.Token.IsCancellationRequested || owner.IoToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsFileError(exception) || exception is InvalidOperationException or TimeoutException)
        {
            if (ReferenceEquals(ownedQemuPreview, owner) && !owner.Token.IsCancellationRequested)
                ReportToolProblem(PreviewProblemSource, OutputChannel.Preview, exception);
        }
        finally
        {
            qemuControlsBusy = false;
            RefreshQemuPreviewControls();
        }
    }

    private async Task SaveQemuCaptureAsync()
    {
        if (ownedQemuPreview is not { Token.IsCancellationRequested: false } owner || qemuControlsBusy ||
            owner.Session.Phase is not (PreviewPhase.Running or PreviewPhase.Paused))
            return;

        qemuControlsBusy = true;
        RefreshQemuPreviewControls();
        try
        {
            byte[] capture = await owner.Control.CaptureAsync(owner.IoToken);
            using var dialog = new SaveFileDialog
            {
                Title = "Shrani posnetek QEMU", Filter = "Slika PNG (*.png)|*.png", DefaultExt = "png",
                InitialDirectory = owner.Session.Root, RestoreDirectory = true,
                FileName = "arcticc-os.png", AddExtension = true, OverwritePrompt = true,
            };
            if (!owner.Token.IsCancellationRequested && dialog.ShowDialog(this) == DialogResult.OK)
            {
                await File.WriteAllBytesAsync(dialog.FileName, capture);
                status.Text = "Posnetek QEMU je shranjen.";
                QueueOutput(OutputChannel.Preview, $"Posnetek QEMU: {dialog.FileName}{Environment.NewLine}");
            }
        }
        catch (OperationCanceledException) when (owner.Token.IsCancellationRequested || owner.IoToken.IsCancellationRequested) { }
        catch (Exception exception) when (IsFileError(exception) || exception is InvalidOperationException or TimeoutException)
        {
            if (ReferenceEquals(ownedQemuPreview, owner) && !owner.Token.IsCancellationRequested)
                ReportToolProblem(PreviewProblemSource, OutputChannel.Preview, exception);
        }
        finally
        {
            qemuControlsBusy = false;
            RefreshQemuPreviewControls();
        }
    }

    private async Task TrackQemuStateAsync(OwnedQemuPreview owner, CancellationToken token)
    {
        using var timer = new PeriodicTimer(QemuStatusInterval);
        while (await timer.WaitForNextTickAsync(token))
        {
            if (qemuControlsBusy)
                continue;
            FreestandingQemuState state = await owner.Control.QueryStateAsync(token);
            if (state == FreestandingQemuState.Stopped)
                return;
            if (state == FreestandingQemuState.Unexpected)
                throw new IOException("QMP je sporočil nepričakovano stanje QEMU.");
            if (!qemuControlsBusy)
                ApplyQemuState(owner, state);
        }
    }

    private void ApplyQemuState(OwnedQemuPreview owner, FreestandingQemuState confirmed)
    {
        if (!ReferenceEquals(ownedQemuPreview, owner) || owner.Token.IsCancellationRequested)
            return;
        if (confirmed == FreestandingQemuState.Paused && owner.Session.Phase == PreviewPhase.Running)
            UpdatePreview(owner.Session, PreviewPhase.Paused, "QMP query-status je potrdil premor.");
        if (confirmed == FreestandingQemuState.Running && owner.Session.Phase == PreviewPhase.Paused)
            UpdatePreview(owner.Session, PreviewPhase.Running, "QMP query-status je potrdil nadaljevanje.");
    }

    private static async Task StopOwnedQemuAsync(Process process, FreestandingQemuControl control)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        if (!process.HasExited)
        {
            try
            {
                await control.QuitAsync(deadline.Token);
                await process.WaitForExitAsync(deadline.Token);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
            {
                StopPreviewProcess(process);
            }
        }
        await process.WaitForExitAsync();
    }
}
