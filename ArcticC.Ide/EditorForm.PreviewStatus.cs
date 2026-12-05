using System.Runtime.InteropServices;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly TabPage previewPage = new("Predogled") { BackColor = PanelColor };
    private readonly Label previewState = ProjectDialogStyle.Label("Pripravljen za zagon");
    private readonly Label previewTarget = ProjectDialogStyle.Label("");
    private readonly Label previewDetail = ProjectDialogStyle.Label("");
    private readonly IdeIconButton previewPanelButton = MakeCommandButton(IdeIcon.PreviewStatus);
    private readonly Button stopPreviewButton = ProjectDialogStyle.Button("Ustavi predogled", icon: IdeIcon.Stop, width: 148);
    private readonly Button showPreviewLogButton = ProjectDialogStyle.Button("Odpri izpis", icon: IdeIcon.Xml, width: 118);
    private readonly Button inspectPreviewButton = ProjectDialogStyle.Button("Preglej postavitev", icon: IdeIcon.Designer, width: 154);
    private readonly Button openPreviewAddressButton = ProjectDialogStyle.Button("Odpri v brskalniku", icon: IdeIcon.Browser, width: 160);
    private readonly Button copyPreviewAddressButton = ProjectDialogStyle.Button("Kopiraj naslov", icon: IdeIcon.Copy, width: 134);
    private readonly TextBox previewAddress = new()
    {
        AccessibleName = "Naslov predogleda", ReadOnly = true, Dock = DockStyle.Fill,
        BackColor = ProjectDialogStyle.Surface, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 0),
    };
    private readonly TableLayoutPanel previewAddressRow = new()
    {
        Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty,
    };
    private readonly RowStyle previewBrowserActionsHeight = new(SizeType.Absolute, 31);
    private readonly RowStyle previewQemuActionsHeight = new(SizeType.Absolute, 0);
    private PreviewSession? previewSession;
    private CancellationTokenSource? activePreviewCancellation;

    private Control CreatePreviewPane()
    {
        var pane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(5), ColumnCount = 1, RowCount = 5,
        };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 31));
        pane.RowStyles.Add(new(SizeType.Absolute, 26));
        pane.RowStyles.Add(previewBrowserActionsHeight);
        pane.RowStyles.Add(previewQemuActionsHeight);
        pane.RowStyles.Add(new(SizeType.Percent, 100));

        previewState.AccessibleName = "Stanje predogleda";
        previewState.ForeColor = TextColor;
        previewDetail.AccessibleName = "Podrobnosti predogleda";
        previewDetail.AutoEllipsis = true;
        previewTarget.AccessibleName = "Cilj predogleda";
        previewTarget.AutoEllipsis = true;
        previewState.AccessibleRole = AccessibleRole.StatusBar;
        pane.Controls.Add(CreateActivityHeader(previewState, [stopPreviewButton, showPreviewLogButton, inspectPreviewButton]), 0, 0);

        var details = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        details.ColumnStyles.Add(new(SizeType.Absolute, 196));
        details.ColumnStyles.Add(new(SizeType.Percent, 100));
        details.Controls.Add(previewTarget, 0, 0);
        details.Controls.Add(previewDetail, 1, 0);
        pane.Controls.Add(details, 0, 1);

        previewAddressRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        previewAddressRow.ColumnStyles.Add(new(SizeType.Absolute, openPreviewAddressButton.Width + 6));
        previewAddressRow.ColumnStyles.Add(new(SizeType.Absolute, copyPreviewAddressButton.Width));
        openPreviewAddressButton.Margin = new Padding(0, 0, 6, 0);
        previewAddressRow.Controls.Add(previewAddress, 0, 0);
        previewAddressRow.Controls.Add(openPreviewAddressButton, 1, 0);
        previewAddressRow.Controls.Add(copyPreviewAddressButton, 2, 0);
        pane.Controls.Add(previewAddressRow, 0, 2);
        pane.Controls.Add(CreateQemuPreviewActions(), 0, 3);
        pane.Controls.Add(qemuBootTimelineView, 0, 4);

        stopPreviewButton.Click += (_, _) =>
        {
            if (activePreviewCancellation is { IsCancellationRequested: false })
                StopProgram();
        };
        showPreviewLogButton.Click += (_, _) => ShowPreviewLog();
        inspectPreviewButton.Click += (_, _) =>
        {
            if (InspectorUrl() is { } address)
                LaunchVisualPreview(address, OutputChannel.Preview);
        };
        shortcuts.SetToolTip(inspectPreviewButton, "Preglej dejanske mere gradnikov v lokalnem spletnem predogledu.");
        openPreviewAddressButton.Click += (_, _) =>
        {
            if (previewSession is { Phase: PreviewPhase.Running, Address: { } address })
                LaunchVisualPreview(address, OutputChannel.Preview);
        };
        copyPreviewAddressButton.Click += (_, _) =>
        {
            if (previewSession is not { Phase: PreviewPhase.Running, Address: { } address })
                return;
            try
            {
                Clipboard.SetText(address.AbsoluteUri);
                status.Text = "Naslov predogleda je kopiran.";
            }
            catch (ExternalException)
            {
                status.Text = "Naslova predogleda ni bilo mogoče kopirati.";
            }
        };
        return pane;
    }

    private void ShowPreviewPane() => activityTabs.SelectedTab = previewPage;

    private void ShowPreviewLog()
    {
        SelectOutputChannel(OutputChannel.Preview);
        activityTabs.SelectedTab = outputPage;
    }

    private PreviewSession BeginPreview(string root, PreviewTarget target)
    {
        var session = new PreviewSession(root, target);
        previewSession = session;
        previewBootTimeline = target == PreviewTarget.Qemu ? new FreestandingBootTimeline() : null;
        ClearProgramOutput(OutputChannel.Preview, showOutput: false);
        ClearOperationProblems(PreviewProblemSource);
        UpdatePreview(session, PreviewPhase.Preparing, "Preverjanje in priprava projektnih datotek …");
        ShowPreviewPane();
        return session;
    }

    private bool UpdatePreview(PreviewSession session, PreviewPhase phase, string? detail = null, Uri? address = null)
    {
        if (Disposing || IsDisposed || !ReferenceEquals(previewSession, session) || !session.TryUpdate(phase, detail, address))
            return false;

        RefreshPreviewPane();
        status.Text = phase switch
        {
            PreviewPhase.Preparing => "Priprava predogleda …",
            PreviewPhase.Starting => "Zagon predogleda …",
            PreviewPhase.Running when session.Address is { } url => $"Predogled · {url.Authority}",
            PreviewPhase.Running => "Predogled deluje",
            PreviewPhase.Paused => "Predogled v premoru",
            PreviewPhase.Stopping => "Ustavljanje predogleda …",
            PreviewPhase.Stopped => "Predogled ustavljen",
            PreviewPhase.Failed => "Napaka pri predogledu",
            _ => status.Text,
        };
        return true;
    }

    private void RefreshPreviewPane()
    {
        previewState.Text = previewSession?.Phase switch
        {
            PreviewPhase.Preparing => "Priprava",
            PreviewPhase.Starting => "Zagon",
            PreviewPhase.Running => "Deluje",
            PreviewPhase.Paused => "V premoru",
            PreviewPhase.Stopping => "Ustavljanje",
            PreviewPhase.Stopped => "Ustavljen",
            PreviewPhase.Failed => "Napaka pri predogledu",
            _ => "Pripravljen za zagon",
        };
        previewState.AccessibleDescription = previewState.Text;
        previewTarget.Text = previewSession?.Target switch
        {
            PreviewTarget.HostedBrowser => "Aplikacija · brskalnik",
            PreviewTarget.SystemBrowser => "ArcticC OS · brskalnik",
            PreviewTarget.Qemu => "ArcticC OS · QEMU",
            _ when workspaceIsFreestanding => "ArcticC OS",
            _ when VisualProjectRoot is not null => "Vizualna aplikacija",
            _ => "",
        };
        previewDetail.Text = previewSession?.Detail ?? (workspaceIsFreestanding
            ? "F5 odpre QEMU. Ctrl+F5 odpre predogled v brskalniku, če projekt vsebuje vizualno postavitev."
            : VisualProjectRoot is not null ? "Ctrl+F5 zažene lokalni predogled v brskalniku." : "Odpri vizualni ali freestanding projekt.");
        previewAddress.Text = previewSession?.Address?.AbsoluteUri ?? "";
        stopPreviewButton.Enabled = previewSession is { IsActive: true, Phase: not PreviewPhase.Stopping } &&
            activePreviewCancellation is { IsCancellationRequested: false };
        openPreviewAddressButton.Enabled = copyPreviewAddressButton.Enabled = previewSession is { Phase: PreviewPhase.Running, Address: not null };
        showPreviewLogButton.Enabled = previewSession is not null;
        inspectPreviewButton.Enabled = InspectorUrl() is not null;
        RefreshQemuPreviewControls();
    }

    private Uri? InspectorUrl() => previewSession is
        { Target: PreviewTarget.HostedBrowser, Phase: PreviewPhase.Running, Address: { IsLoopback: true } address }
        ? new UriBuilder(address) { Query = "inspect=1" }.Uri : null;

    private void ResetPreviewPane()
    {
        previewSession = null;
        previewBootTimeline = null;
        RefreshPreviewPane();
    }
}
