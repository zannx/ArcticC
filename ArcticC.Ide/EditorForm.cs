using System.Text;
using ArcticC.Projects;
using UiTimer = System.Windows.Forms.Timer;

namespace ArcticC.Ide;

internal sealed partial class EditorForm : Form
{
    private const int OutputLimit = 200_000;
    private const string FileFilter = "ArcticC (*.arcticc)|*.arcticc|Vse datoteke (*.*)|*.*";
    private const string OpenFileFilter = "ArcticC (*.arcticc, *.arcticui)|*.arcticc;*.arcticui|Vse datoteke (*.*)|*.*";
    private const string StarterSource = """
        #jezik sl

        ° Pritisni F5 za zagon primera. °
        func vsota(meja) {
            rezultat = 0;
            za (i = 1; i <= meja; i = i + 1) {
                rezultat = rezultat + i;
            }
            vrni rezultat;
        }

        izpisi("Vsota od 1 do 5 je ");
        izpisi(vsota(5));
        izpisi(".\n");
        """;

    private static readonly Color Canvas = Color.FromArgb(21, 29, 42);
    private static readonly Color PanelColor = Color.FromArgb(27, 38, 55);
    private static readonly Color Border = Color.FromArgb(56, 73, 96);
    private static readonly Color TextColor = Color.FromArgb(220, 231, 245);
    private static readonly Color MutedText = Color.FromArgb(164, 184, 209);
    private static readonly Color Accent = Color.FromArgb(133, 219, 193);

    private readonly RichTextBox console = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        BackColor = Color.FromArgb(14, 21, 32),
        ForeColor = TextColor,
        Font = new Font("Consolas", 11),
        DetectUrls = false,
        AccessibleName = "Izpis programa",
    };
    private readonly TextBox consoleInput = new()
    {
        Dock = DockStyle.Fill,
        Enabled = false,
        BackColor = Color.FromArgb(16, 23, 34),
        ForeColor = TextColor,
        BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "Vnos za preberi() · Enter",
        AccessibleName = "Vnos programa",
    };
    private readonly Label status = MakeLabel("Pripravljeno");
    private readonly Label position = MakeLabel(string.Empty);
    private readonly Button newButton = MakeButton("Nova");
    private readonly Button openButton = MakeButton("Odpri");
    private readonly Button saveButton = MakeButton("Shrani");
    private readonly Button runButton = MakeButton("Zaženi", primary: true);
    private readonly Button stopButton = MakeButton("Ustavi");
    private readonly Button browserPreviewButton = MakeButton("V brskalniku");
    private readonly UiTimer highlightTimer = new() { Interval = 140 };
    private readonly UiTimer outputTimer = new() { Interval = 70 };
    private readonly ToolTip shortcuts = new();
    private readonly object outputLock = new();
    private readonly StringBuilder pendingOutput = new();

    private bool closeWhenStopped;
    private EditorRun? activeRun;
    private CancellationTokenSource? activeCancellation;
    private int capturedCharacters;
    private bool outputTruncated;
    private bool IsProgramActive => activeRun is not null || IsBuilding || IsDebugging || IsPixelPreviewing;
    private bool CanStartProgram => !IsProgramActive && !IsDocumentLocked;

    internal EditorForm(string? initialPath, ProjectWorkspace? initialProject = null)
    {
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1080, 770);
        MinimumSize = new Size(720, 540);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Canvas;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 10);

        var panes = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            BackColor = Canvas,
            FixedPanel = FixedPanel.Panel2,
        };
        panes.Panel1.Controls.Add(CreateEditorWorkspace());
        panes.Panel2.Controls.Add(CreateConsolePane());

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(12, 0, 12, 0),
            ColumnCount = 1,
            RowCount = 4,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 59));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        layout.Controls.Add(CreateToolbar(), 0, 0);
        layout.Controls.Add(CreateBuildToolbar(), 0, 1);
        layout.Controls.Add(CreateExplorerWorkspace(panes), 0, 2);
        layout.Controls.Add(CreateStatusBar(), 0, 3);
        Controls.Add(layout);
        InitializeModuleHints();
        InitializeDiagnostics();
        InitializeDocumentTabs();

        highlightTimer.Tick += (_, _) =>
        {
            highlightTimer.Stop();
            editor.ApplyHighlighting();
            UpdatePosition();
        };
        outputTimer.Tick += (_, _) => FlushOutput();
        consoleInput.KeyDown += OnConsoleInput;
        FormClosing += OnClosing;

        AddDocument(initialProject is null ? StarterSource + "\n" : string.Empty, path: null, initial: true);
        SetRunControls();
        Shown += (_, _) =>
        {
            InitializeExplorerWidth();
            panes.SplitterDistance = panes.Height - 199;
            panes.Panel1MinSize = 125;
            panes.Panel2MinSize = 124;
            if (initialProject is not null)
                ApplyProject(initialProject);
            else if (initialPath is not null)
                OpenPath(initialPath);
            activeDocument.FocusContents();
        };
    }

    private Control CreateToolbar()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        var title = MakeLabel("ArcticC IDE", TextColor);
        title.AutoSize = true;
        title.Font = new Font(Font, FontStyle.Bold);
        title.Margin = new Padding(2, 11, 22, 0);
        toolbar.Controls.Add(title);

        AddToolbarButton(toolbar, newButton, "Nova datoteka (Ctrl+N)", NewDocument);
        AddToolbarButton(toolbar, openButton, "Odpri datoteko (Ctrl+O)", OpenDocument);
        AddToolbarButton(toolbar, saveButton, "Shrani datoteko (Ctrl+S)", () => SaveDocument());
        runButton.Margin = new Padding(18, 1, 5, 0);
        AddToolbarButton(toolbar, runButton, "Zaženi program (F5)", () => _ = RunDocumentAsync());
        AddToolbarButton(toolbar, stopButton, "Ustavi program (Shift+F5)", StopProgram);
        browserPreviewButton.Width = 108;
        AddToolbarButton(toolbar, browserPreviewButton, "Odpri predogled na localhostu (Ctrl+F5)",
            () => _ = RunDocumentAsync(browserPreview: true));
        debugButton.Width = 108;
        AddToolbarButton(toolbar, debugButton, "Razhrošči samostojni .exe (F6)", StartOrResumeDebug);
        return toolbar;
    }

    private void AddToolbarButton(FlowLayoutPanel toolbar, Button button, string tip, Action clicked)
    {
        button.Click += (_, _) => clicked();
        shortcuts.SetToolTip(button, tip);
        toolbar.Controls.Add(button);
    }

    private Control CreateEditorPane()
    {
        var pane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = PanelColor,
            Padding = new Padding(1),
            ColumnCount = 1,
            RowCount = 2,
        };
        pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        pane.RowStyles.Add(diagnosticRow);
        pane.Controls.Add(documentTabs, 0, 0);
        pane.Controls.Add(diagnosticLink, 0, 1);
        return pane;
    }

    private Control CreateConsolePane()
    {
        var pane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = PanelColor,
            Padding = new Padding(1),
            ColumnCount = 1,
            RowCount = 3,
        };
        pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        var label = MakeLabel("Izpis", TextColor);
        label.Padding = new Padding(9, 0, 0, 0);
        pane.Controls.Add(label, 0, 0);
        var inset = new Panel { Dock = DockStyle.Fill, BackColor = console.BackColor, Padding = new Padding(11, 4, 6, 4) };
        inset.Controls.Add(console);
        pane.Controls.Add(inset, 0, 1);
        consoleInput.Margin = new Padding(6, 5, 6, 3);
        pane.Controls.Add(consoleInput, 0, 2);
        return pane;
    }

    private Control CreateStatusBar()
    {
        var bar = new Panel { Dock = DockStyle.Fill };
        status.Dock = DockStyle.Left;
        status.AutoSize = true;
        status.Padding = new Padding(3, 5, 0, 0);
        position.Dock = DockStyle.Right;
        position.AutoSize = true;
        position.Padding = new Padding(0, 5, 3, 0);
        bar.Controls.Add(status);
        bar.Controls.Add(position);
        return bar;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (ProcessDebugKey(keys))
            return true;

        if (ProcessModuleHintsKey(keys))
            return true;

        switch (keys)
        {
            case Keys.Control | Keys.Z when !IsDocumentLocked &&
                activeDocument.VisualEditor is { ShowingDesigner: true, Designer.IsEditingProperties: false }:
                editor.Undo();
                RefreshVisualDesigner(activeDocument);
                return true;
            case Keys.Control | Keys.Y when !IsDocumentLocked &&
                activeDocument.VisualEditor is { ShowingDesigner: true, Designer.IsEditingProperties: false }:
                editor.Redo();
                RefreshVisualDesigner(activeDocument);
                return true;
            case Keys.Control | Keys.N:
                if (!IsDocumentLocked)
                    NewDocument();
                return true;
            case Keys.Control | Keys.O:
                if (!IsDocumentLocked)
                    OpenDocument();
                return true;
            case Keys.Control | Keys.S:
                if (!IsDocumentLocked)
                    SaveDocument();
                return true;
            case Keys.Control | Keys.W:
                CloseDocument(activeDocument);
                return true;
            case Keys.Control | Keys.Tab:
                CycleDocumentTabs(1);
                return true;
            case Keys.Control | Keys.Shift | Keys.Tab:
                CycleDocumentTabs(-1);
                return true;
            case Keys.Control | Keys.Shift | Keys.B:
                _ = BuildWorkspaceAsync();
                return true;
            case Keys.Control | Keys.Shift | Keys.E:
                ToggleExplorer();
                return true;
            case Keys.F5:
                _ = RunDocumentAsync();
                return true;
            case Keys.Control | Keys.F5 when VisualProjectRoot is not null:
                _ = RunDocumentAsync(browserPreview: true);
                return true;
            case Keys.Shift | Keys.F5:
                StopProgram();
                return true;
            default:
                return base.ProcessCmdKey(ref message, keys);
        }
    }

    private async Task RunDocumentAsync(bool browserPreview = false)
    {
        if (!CanStartProgram)
            return;

        VisualPreview? preview = null;
        if (VisualProjectRoot is { } visualRoot)
        {
            bool freestanding;
            try
            {
                freestanding = ProjectManifest.Load(Path.Combine(visualRoot, ProjectManifest.ManifestFileName)).IsFreestanding;
            }
            catch (Exception exception) when (IsFileError(exception) || exception is ProjectManifestException)
            {
                ShowFileError("Projekta ni bilo mogoče prebrati.", exception);
                return;
            }

            if (freestanding && !browserPreview)
            {
                if (SaveVisualWorkspace(visualRoot))
                    await RunFreestandingPreviewAsync(visualRoot);
                return;
            }

            using var hosting = new VisualHostDialog(loopbackOnly: browserPreview);
            if (hosting.ShowDialog(this) != DialogResult.OK || !SaveVisualWorkspace(visualRoot))
                return;
            preview = new VisualPreview(visualRoot, hosting.Address, hosting.Port);
            if (freestanding)
            {
                await RunFreestandingPreviewAsync(visualRoot, preview);
                return;
            }
        }
        else if (browserPreview || activeDocument.IsVisualLayout)
        {
            MessageBox.Show(this, "Odpri vizualni projekt z datoteko arcticc.json in postavitvijo layout.arcticui.",
                "Vizualna aplikacija", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ClearProgramOutput();

        using var cancellation = new CancellationTokenSource();
        using var run = preview is null ? new EditorRun(editor.Text, documentPath) : new EditorRun(preview);
        activeRun = run;
        activeCancellation = cancellation;
        SetRunControls();
        status.Text = preview is null ? "Izvajanje …" : "Zagon vizualne aplikacije …";
        outputTimer.Start();
        if (preview is null)
            consoleInput.Focus();

        try
        {
            int exitCode = await run.RunAsync(QueueOutput, cancellation.Token,
                url => BeginInvoke(() => OpenVisualPreview(run, url)));
            status.Text = exitCode == 0 ? "Končano" : $"Napaka pri izvajanju · koda {exitCode}";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = "Ustavljeno";
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            QueueOutput($"Zagon ni uspel. {exception.Message}{Environment.NewLine}");
            status.Text = "Zagon ni uspel";
        }
        finally
        {
            outputTimer.Stop();
            FlushOutput();
            bool restoreEditorFocus = consoleInput.Focused;
            activeCancellation = null;
            activeRun = null;
            SetRunControls();
            if (restoreEditorFocus)
                activeDocument.FocusContents();
            if (closeWhenStopped)
                BeginInvoke(Close);
        }
    }

    private async void OnConsoleInput(object? sender, KeyEventArgs args)
    {
        if (args.KeyCode != Keys.Enter)
            return;

        args.SuppressKeyPress = true;
        if (activeRun is not { } run)
        {
            await SendDebugInputAsync();
            return;
        }
        string line = consoleInput.Text;
        consoleInput.Clear();
        try
        {
            await run.SendLineAsync(line);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
        {
            if (ReferenceEquals(activeRun, run))
                status.Text = "Vnosa ni bilo mogoče poslati";
        }
    }

    private void StopProgram()
    {
        if ((activeCancellation ?? nativeDebugCancellation ?? buildCancellation ?? pixelPreviewCancellation)
            is not { IsCancellationRequested: false } cancellation)
            return;
        status.Text = "Ustavljanje …";
        stopButton.Enabled = false;
        consoleInput.Enabled = false;
        cancellation.Cancel();
        UpdateDebugControls();
    }

    private void OnClosing(object? sender, FormClosingEventArgs args)
    {
        if (explorer.IsTransferring)
        {
            args.Cancel = true;
            closeAfterExplorerTransfer = true;
            return;
        }

        if (closeWhenStopped)
        {
            args.Cancel = IsProgramActive;
            return;
        }
        if (!OpenDocuments.ToArray().All(ConfirmSave))
        {
            args.Cancel = true;
            return;
        }
        if (IsProgramActive)
        {
            args.Cancel = true;
            closeWhenStopped = true;
            documentTabs.Enabled = false;
            SetRunControls();
            StopProgram();
        }
    }

    private void QueueOutput(string chunk)
    {
        lock (outputLock)
        {
            if (outputTruncated)
                return;
            int count = Math.Min(chunk.Length, OutputLimit - capturedCharacters);
            pendingOutput.Append(chunk.AsSpan(0, count));
            capturedCharacters += count;
            if (count < chunk.Length)
            {
                outputTruncated = true;
                pendingOutput.Append("\n[Izpis je skrajšan.]\n");
            }
        }
    }

    private void ClearProgramOutput()
    {
        console.Clear();
        consoleInput.Clear();
        lock (outputLock)
        {
            pendingOutput.Clear();
            capturedCharacters = 0;
            outputTruncated = false;
        }
    }

    private void FlushOutput()
    {
        string chunk;
        lock (outputLock)
        {
            if (pendingOutput.Length == 0)
                return;
            chunk = pendingOutput.ToString();
            pendingOutput.Clear();
        }
        console.AppendText(chunk);
    }

    private void SetRunControls()
    {
        runButton.Enabled = CanStartProgram;
        UpdateBrowserPreviewControl();
        stopButton.Enabled = activeCancellation is { IsCancellationRequested: false }
            || nativeDebugCancellation is { IsCancellationRequested: false }
            || buildCancellation is { IsCancellationRequested: false }
            || pixelPreviewCancellation is { IsCancellationRequested: false };
        consoleInput.Enabled = activeRun is { IsVisualPreview: false } || debugInferiorRunning;
        UpdateDebugControls();
        UpdateBuildControls();
    }

    private void ScheduleHighlight()
    {
        highlightTimer.Stop();
        highlightTimer.Start();
    }

    private void UpdatePosition()
    {
        int line = editor.GetLineFromCharIndex(editor.SelectionStart);
        int column = editor.SelectionStart - editor.GetFirstCharIndexFromLine(line);
        position.Text = $"Vrstica {line + 1}, stolpec {column + 1}";
    }

    private void ShowFileError(string message, Exception exception) =>
        MessageBox.Show(this, message + "\n\n" + exception.Message, "ArcticC IDE", MessageBoxButtons.OK, MessageBoxIcon.Error);

    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static Label MakeLabel(string text, Color? color = null) => new()
    {
        Text = text,
        ForeColor = color ?? MutedText,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
    };

    private static Button MakeButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = primary ? Color.FromArgb(15, 44, 37) : TextColor,
            BackColor = primary ? Accent : PanelColor,
            Margin = new Padding(0, 1, 5, 0),
            Size = new Size(78, 35),
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(167, 234, 213) : Border;
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            HideModuleHints();
            moduleHintsTimer.Dispose();
            diagnosticWork?.Cancel();
            diagnosticsTimer.Dispose();
            highlightTimer.Dispose();
            outputTimer.Dispose();
            shortcuts.Dispose();
        }
        base.Dispose(disposing);
    }
}
