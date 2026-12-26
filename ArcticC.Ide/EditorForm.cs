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

        izpiši("Vsota od 1 do 5 je ");
        izpiši(vsota(5));
        izpiši(".\n");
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
    private readonly IdeIconButton newButton = MakeCommandButton(IdeIcon.NewFile);
    private readonly IdeIconButton openButton = MakeCommandButton(IdeIcon.OpenFile);
    private readonly IdeIconButton saveButton = MakeCommandButton(IdeIcon.Save);
    private readonly IdeIconButton runButton = MakeCommandButton(IdeIcon.Run, primary: true);
    private readonly IdeIconButton runCurrentButton = MakeCommandButton(IdeIcon.RunFile);
    private readonly IdeIconButton safeRunButton = MakeCommandButton(IdeIcon.SafeRun);
    private readonly IdeIconButton stopButton = MakeCommandButton(IdeIcon.Stop);
    private readonly IdeIconButton browserPreviewButton = MakeCommandButton(IdeIcon.Browser);
    private readonly IdeIconButton projectSearchButton = MakeCommandButton(IdeIcon.Search);
    private readonly IdeIconButton definitionButton = MakeCommandButton(IdeIcon.Definition);
    private readonly IdeIconButton problemsButton = MakeCommandButton(IdeIcon.Problems);
    private readonly IdeIconButton testButton = MakeCommandButton(IdeIcon.Tests);
    private readonly IdeIconButton commandPaletteButton = MakeCommandButton(IdeIcon.Commands);
    private readonly List<IdeIconButton> toolbarCommands = [];
    private readonly UiTimer highlightTimer = new() { Interval = 140 };
    private readonly UiTimer outputTimer = new() { Interval = 70 };
    private const int CommandHintDelay = 700;
    private const int CommandHintDuration = 7000;
    private readonly ToolTip shortcuts = new()
    {
        InitialDelay = CommandHintDelay,
        ReshowDelay = CommandHintDelay,
        AutoPopDelay = CommandHintDuration,
    };
    private readonly ToolTip inactiveCommandHint = new();
    private readonly UiTimer inactiveCommandHintTimer = new() { Interval = CommandHintDelay };
    private IdeIconButton? hoveredInactiveCommand;
    private readonly object outputLock = new();

    private bool closeWhenStopped;
    private EditorRun? activeRun;
    private CancellationTokenSource? activeCancellation;
    private bool IsProgramActive => activeRun is not null || IsBuilding || IsDebugging || IsPixelPreviewing ||
        appPackageBuildInProgress || testCancellation is not null;
    private bool CanStartProgram => !IsProgramActive && !IsDocumentLocked;
    private bool CanChangeWorkspace => CanStartProgram;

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
        panes.Panel2.Controls.Add(CreateActivityPane());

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
        recoveryTimer.Tick += (_, _) => FlushRecoveryChanges();
        inactiveCommandHintTimer.Tick += (_, _) => ShowInactiveCommandHint();
        Deactivate += OnCommandHintDeactivated;
        Deactivate += (_, _) => definitionWork?.Cancel();
        consoleInput.KeyDown += OnConsoleInput;
        FormClosing += OnClosing;
        FormClosed += (_, args) => FinishRecovery(args);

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
            ShowRecovery(automatic: true);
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

        AddToolbarButton(toolbar, newButton, "Nova datoteka", "Nova datoteka (Ctrl+N)", NewDocument);
        AddToolbarButton(toolbar, openButton, "Odpri datoteko", "Odpri datoteko (Ctrl+O)", OpenDocument);
        AddToolbarButton(toolbar, saveButton, "Shrani datoteko", "Shrani datoteko (Ctrl+S)", () => SaveDocument());
        runButton.Margin = new Padding(18, 1, 5, 0);
        AddToolbarButton(toolbar, runButton, "Zaženi program", "Zaženi program (F5)", () => _ = RunWorkspaceAsync());
        AddToolbarButton(toolbar, runCurrentButton, "Zaženi trenutno datoteko", "Zaženi trenutno datoteko (Ctrl+Alt+F5)",
            () => _ = RunCurrentDocumentAsync());
        AddToolbarButton(toolbar, safeRunButton, "Varni zagon", "Varni zagon datoteke brez pisanja in omrežja (Ctrl+Shift+F5)",
            () => _ = RunCurrentDocumentAsync(safe: true));
        AddToolbarButton(toolbar, stopButton, "Ustavi program", "Ustavi program (Shift+F5)", StopProgram);
        AddToolbarButton(toolbar, browserPreviewButton, "Predogled v brskalniku", "Odpri lokalni predogled v brskalniku (Ctrl+F5)",
            () => _ = RunWorkspaceAsync(browserPreview: true));
        AddToolbarButton(toolbar, debugButton, "Razhrošči program", "Razhrošči izvorno kodo (F6)", StartOrResumeDebug);
        AddToolbarButton(toolbar, projectSearchButton, "Iskanje po projektu", "Poišči besedilo po projektu (Ctrl+Shift+F)", ShowProjectSearch);
        AddToolbarButton(toolbar, definitionButton, "Pojdi na definicijo", "Pojdi na definicijo ali dogodek (F12)", () => _ = NavigateToDefinitionAsync());
        AddToolbarButton(toolbar, problemsButton, "Težave", "Pokaži seznam težav (Ctrl+Shift+M)", ShowProblemsPane);
        AddToolbarButton(toolbar, testButton, "Zaženi teste", "Zaženi teste projekta (Ctrl+Alt+T)", () => _ = RunProjectTestsAsync());
        AddToolbarButton(toolbar, previewPanelButton, "Stanje predogleda", "Pokaži stanje predogleda (Ctrl+Alt+V)", ShowPreviewPane);
        commandPaletteButton.Click += (_, _) => ShowCommandPalette();
        toolbar.Controls.Add(WrapCommandButton(commandPaletteButton, "Paleta ukazov", "Poišči ukaz (Ctrl+Shift+P)"));
        return toolbar;
    }

    private void AddToolbarButton(FlowLayoutPanel toolbar, IdeIconButton button, string name, string tip, Action clicked)
    {
        button.Click += (_, _) => clicked();
        toolbarCommands.Add(button);
        toolbar.Controls.Add(WrapCommandButton(button, name, tip));
    }

    private void ShowCommandPalette()
    {
        var commands = new List<IdeQuickItem>
        {
            new("Hitro odpri datoteko", "Poišči datoteko po imenu ali poti", IdeIcon.Search,
                ShowQuickOpen, "Ctrl+P", !IsDocumentLocked),
            new("Zapri zavihek", "Zapri trenutni dokument", IdeIcon.Close,
                () => CloseDocument(activeDocument), "Ctrl+W", !IsDocumentLocked),
            new("Obnovitev dela", "Odpri neshranjene osnutke iz prejšnje seje", IdeIcon.Refresh,
                () => ShowRecovery(), Enabled: !IsDocumentLocked),
            new("Nazaj na prejšnje mesto", "Vrni se na mesto pred skokom na definicijo", IdeIcon.NavigateBack,
                NavigateBack, "Alt+←", !IsDocumentLocked && navigationHistory.Count > 0),
            new("Poišči uporabe simbola", "Poišči klice iste funkcije ali konstruktorja", IdeIcon.Search,
                () => _ = FindReferencesAsync(), "Alt+F7", CanFindReferences),
            new("Preimenuj simbol", "Pripravi predogled varnega preimenovanja funkcije", IdeIcon.Rename,
                RenameSourceSymbol, "Shift+F6", CanFindReferences),
            new("Samodejno uvozi simbol", "Dodaj uvoz za funkcijo ali konstruktor pod kazalcem", IdeIcon.Search,
                () => _ = RefactorModuleAsync(move: false), "Ctrl+.", CanFindReferences && documentPath is not null),
            new("Premakni funkcijo v modul", "Premakni deklaracijo in posodobi klice v projektu", IdeIcon.Rename,
                () => _ = RefactorModuleAsync(move: true), "Ctrl+Shift+R", CanFindReferences && documentPath is not null),
            new("Graf odvisnosti", "Pokaži uvoze med moduli projekta", IdeIcon.Project,
                ShowDependencyGraph, Enabled: !IsDocumentLocked),
            new("Shrani vse", "Shrani vse spremenjene zavihke", IdeIcon.Save,
                SaveAllDocuments, "Ctrl+Shift+S", !IsDocumentLocked),
            new("Objavi projekt na GitHubu", "Preglej shranjene datoteke in ustvari nov repozitorij", IdeIcon.Upload,
                ShowGitHubPublish, Enabled: CanPublishProject),
            new("Zmogljivost", "Pokaži trajanje, CPU in izmerjeni pomnilnik", IdeIcon.Memory,
                () => activityTabs.SelectedTab = performancePage),
            new("Razhrošči z GDB", "Prevedi program z GCC in odpri sejo GDB", IdeIcon.Debug,
                StartGdbDebug, "Ctrl+F6", CanStartProgram && !workspaceIsFreestanding && CanRunProject),
        };
        if (!bootImageInspectorButton.Visible)
            commands.Add(new(BootImageInspectorName, BootImageInspectorHint, IdeIcon.Search, ShowBootImageInspector, Enabled: !IsDocumentLocked));
        if (!arcticFsBrowserButton.Visible)
            commands.Add(new(ArcticFsBrowserName, ArcticFsBrowserHint, IdeIcon.OpenFile, ShowArcticFsBrowser, Enabled: !IsDocumentLocked));
        if (!kernelDiagnosticsButton.Visible)
            commands.Add(new(KernelDiagnosticsName, KernelDiagnosticsHint, IdeIcon.Problems, ShowKernelDiagnostics, Enabled: !IsDocumentLocked));
        if (workspaceIsFreestanding && workspaceProjectRoot is { } systemRoot)
        {
            commands.Add(new("Razhrošči jedro x86 v QEMU", "Zaženi jedro s simboli v zasebni seji GDB", IdeIcon.Debug,
                () => _ = RunKernelDebugAsync(systemRoot), Enabled: CanStartProgram));
            if (!osScenarioButton.Visible)
                commands.Add(new(OsScenarioCommand, OsScenarioHint, IdeIcon.Tests, () => _ = RunOsScenarioTestsAsync(),
                    Enabled: CanStartProgram));
            commands.Add(new("Odpri rezultate preizkusov OS", "Odpri mapo zadnjega poročila", IdeIcon.OpenFile,
                OpenOsScenarioReportFolder, Enabled: OsScenarioReportFolder is not null));
        }
        foreach (IdeIconButton button in toolbarCommands)
        {
            if (!button.Visible || button.AccessibleName is not string name)
                continue;

            string detail = button.AccessibleDescription ?? "";
            string? shortcut = null;
            int shortcutStart = detail.LastIndexOf(" (", StringComparison.Ordinal);
            if (shortcutStart >= 0 && detail.EndsWith(')'))
            {
                shortcut = detail[(shortcutStart + 2)..^1];
                detail = detail[..shortcutStart];
            }

            commands.Add(new IdeQuickItem(name, detail == name ? "" : detail, button.Icon, button.PerformClick, shortcut, button.Enabled));
        }

        using var picker = new IdeQuickPicker("Paleta ukazov", "Poišči ukaz ali bližnjico", commands);
        if (picker.ShowDialog(this) == DialogResult.OK && picker.SelectedItem is { Enabled: true } item)
            item.Execute();
    }

    private Control WrapCommandButton(IdeIconButton button, string name, string tip)
    {
        var slot = new Panel
        {
            Size = button.Size,
            Margin = button.Margin,
            Dock = button.Dock,
            TabStop = false,
        };
        button.Margin = Padding.Empty;
        button.Dock = DockStyle.Fill;
        slot.Controls.Add(button);
        slot.MouseEnter += (_, _) => TrackInactiveCommand(button);
        slot.MouseLeave += (_, _) =>
        {
            if (ReferenceEquals(hoveredInactiveCommand, button))
                HideInactiveCommandHint();
        };
        button.EnabledChanged += (_, _) =>
        {
            if (button.Enabled && ReferenceEquals(hoveredInactiveCommand, button))
                HideInactiveCommandHint();
            else if (!button.Enabled && slot.Visible && slot.RectangleToScreen(slot.ClientRectangle).Contains(MousePosition))
                TrackInactiveCommand(button);
        };
        SetCommandHint(button, name, tip);
        return slot;
    }

    private void SetCommandHint(IdeIconButton button, string name, string tip)
    {
        if (button.AccessibleName != name)
            button.AccessibleName = name;
        if (shortcuts.GetToolTip(button) != tip)
        {
            button.AccessibleDescription = tip;
            shortcuts.SetToolTip(button, tip);
        }
    }

    private void TrackInactiveCommand(IdeIconButton button)
    {
        if (button.Enabled || ReferenceEquals(hoveredInactiveCommand, button))
            return;

        HideInactiveCommandHint();
        hoveredInactiveCommand = button;
        inactiveCommandHintTimer.Start();
    }

    private void ShowInactiveCommandHint()
    {
        inactiveCommandHintTimer.Stop();
        if (hoveredInactiveCommand is { Enabled: false, Visible: true, Parent: { } slot } button &&
            ContainsFocus && slot.RectangleToScreen(slot.ClientRectangle).Contains(MousePosition))
            inactiveCommandHint.Show(shortcuts.GetToolTip(button), slot, 0, slot.ClientSize.Height + 2, CommandHintDuration);
        else
            HideInactiveCommandHint();
    }

    private void HideInactiveCommandHint()
    {
        inactiveCommandHintTimer.Stop();
        if (hoveredInactiveCommand?.Parent is { } slot)
            inactiveCommandHint.Hide(slot);
        hoveredInactiveCommand = null;
    }

    private void OnCommandHintDeactivated(object? sender, EventArgs e) => HideInactiveCommandHint();

    private static void SetCommandVisible(IdeIconButton button, bool visible)
    {
        if (button.Parent is { } slot)
            slot.Visible = visible;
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
        pane.Controls.Add(CreateOutputSelector(), 0, 0);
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
            case Keys.Control | Keys.Shift | Keys.P:
                ShowCommandPalette();
                return true;
            case Keys.Control | Keys.P:
                ShowQuickOpen();
                return true;
            case Keys.Control | Keys.Shift | Keys.F:
                ShowProjectSearch();
                return true;
            case Keys.Control | Keys.Shift | Keys.M:
                ShowProblemsPane();
                return true;
            case Keys.Control | Keys.Alt | Keys.T:
                _ = RunProjectTestsAsync();
                return true;
            case Keys.Control | Keys.Alt | Keys.V:
                ShowPreviewPane();
                return true;
            case Keys.F12:
                _ = NavigateToDefinitionAsync();
                return true;
            case Keys.Alt | Keys.F7:
                _ = FindReferencesAsync();
                return true;
            case Keys.Shift | Keys.F6:
                RenameSourceSymbol();
                return true;
            case Keys.Control | Keys.OemPeriod:
                _ = RefactorModuleAsync(move: false);
                return true;
            case Keys.Control | Keys.Shift | Keys.R:
                _ = RefactorModuleAsync(move: true);
                return true;
            case Keys.Control | Keys.Shift | Keys.S:
                SaveAllDocuments();
                return true;
            case Keys.Alt | Keys.Left:
                NavigateBack();
                return true;
            case Keys.Escape when definitionWork is not null:
                definitionWork.Cancel();
                return true;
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
                _ = RunWorkspaceAsync();
                return true;
            case Keys.Control | Keys.F5 when VisualProjectRoot is not null:
                _ = RunWorkspaceAsync(browserPreview: true);
                return true;
            case Keys.Control | Keys.Alt | Keys.F5:
                _ = RunCurrentDocumentAsync();
                return true;
            case Keys.Control | Keys.Shift | Keys.F5:
                _ = RunCurrentDocumentAsync(safe: true);
                return true;
            case Keys.Shift | Keys.F5:
                StopProgram();
                return true;
            default:
                return base.ProcessCmdKey(ref message, keys);
        }
    }

    private async Task RunHostedAsync(EditorRun requestedRun, PreviewSession? session = null, bool openBrowser = true)
    {
        using var run = requestedRun;
        if (session is null)
            ClearProgramOutput();
        using var cancellation = new CancellationTokenSource();
        activeRun = run;
        activeCancellation = cancellation;
        if (session is not null)
        {
            activePreviewCancellation = cancellation;
            UpdatePreview(session, PreviewPhase.Starting, "Zaganjam lokalni spletni strežnik …");
        }
        SetRunControls();
        outputTimer.Start();
        if (session is null)
        {
            status.Text = run.IsRestricted ? "Varni zagon · samo branje · brez omrežja …" : "Izvajanje …";
            consoleInput.Focus();
        }

        OutputChannel channel = session is null ? OutputChannel.Program : OutputChannel.Preview;
        try
        {
            int exitCode = await run.RunAsync(chunk => QueueOutput(channel, chunk), cancellation.Token,
                session is null ? null : url => PostPreviewCallback(() => HostedPreviewReady(run, session, url, openBrowser)));
            if (session is null)
                status.Text = exitCode == 0 ? "Končano" : $"Napaka pri izvajanju · koda {exitCode}";
            else if (exitCode == 0)
                UpdatePreview(session, PreviewPhase.Stopped, "Strežnik je zaprt.");
            else
            {
                string message = $"Strežnik se je končal s kodo {exitCode}. Podrobnosti so v izpisu.";
                ReportOperationProblem(PreviewProblemSource, message);
                UpdatePreview(session, PreviewPhase.Failed, message);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (session is null)
                status.Text = "Ustavljeno";
            else
                UpdatePreview(session, PreviewPhase.Stopped, "Strežnik je zaprt.");
        }
        catch (Exception exception) when (IsFileError(exception) ||
            exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (session is null)
            {
                QueueOutput($"Zagon ni uspel. {exception.Message}{Environment.NewLine}");
                status.Text = "Zagon ni uspel";
            }
            else
            {
                ReportToolProblem(PreviewProblemSource, channel, exception);
                UpdatePreview(session, PreviewPhase.Failed, exception.Message);
            }
        }
        finally
        {
            if (run.Measurement is { } measurement)
                RecordProcessMeasurement(session is null ? "Interpreter" : "Spletni predogled", workspaceProjectRoot, measurement);
            outputTimer.Stop();
            FlushOutput();
            bool restoreEditorFocus = consoleInput.Focused;
            activeCancellation = null;
            activeRun = null;
            if (ReferenceEquals(activePreviewCancellation, cancellation))
                activePreviewCancellation = null;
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
        if ((activeCancellation ?? nativeDebugCancellation ?? buildCancellation ?? pixelPreviewCancellation ??
                appPackageCancellation ?? testCancellation)
            is not { IsCancellationRequested: false } cancellation)
            return;
        status.Text = "Ustavljanje …";
        stopButton.Enabled = false;
        consoleInput.Enabled = false;
        if (ReferenceEquals(activePreviewCancellation, cancellation) && previewSession is { } preview)
            UpdatePreview(preview, PreviewPhase.Stopping, "Čakam, da se predogled zapre …");
        cancellation.Cancel();
        UpdateDebugControls();
    }

    private void OnClosing(object? sender, FormClosingEventArgs args)
    {
        if (args.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
            FlushRecoveryChanges();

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

    private void SetRunControls()
    {
        UpdateExplorerWorkspaceControls();
        projectSearchButton.Enabled = !IsDocumentLocked;
        definitionButton.Enabled = CanNavigateDefinition;
        testButton.Enabled = CanStartProgram && (workspaceProjectRoot ?? explorer.RootPath) is not null;
        if (workspaceProjectRoot is null)
            SetCommandHint(runButton, "Zaženi program", "Zaženi program (F5)");
        else
            SetCommandHint(runButton, "Zaženi projekt", "Zaženi projekt (F5)");
        runButton.Enabled = CanStartProgram && CanRunProject;
        SetCommandVisible(runCurrentButton, workspaceProjectRoot is not null);
        runCurrentButton.Enabled = CanStartProgram && CanRunCurrentDocument;
        safeRunButton.Enabled = CanStartProgram && CanRunCurrentDocument;
        UpdateBrowserPreviewControl();
        stopButton.Enabled = activeCancellation is { IsCancellationRequested: false }
            || nativeDebugCancellation is { IsCancellationRequested: false }
            || buildCancellation is { IsCancellationRequested: false }
            || pixelPreviewCancellation is { IsCancellationRequested: false }
            || appPackageCancellation is { IsCancellationRequested: false }
            || testCancellation is { IsCancellationRequested: false };
        consoleInput.Enabled = activeRun is { IsVisualPreview: false } ||
            debugInferiorRunning && (nativeSession?.HasLocalTerminal == true || sourceDebugInput is not null);
        UpdateDebugControls();
        UpdateBuildControls();
        UpdateActivityControls();
        RefreshPreviewPane();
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

    private static IdeIconButton MakeCommandButton(IdeIcon icon, bool primary = false)
    {
        var button = new IdeIconButton(icon)
        {
            FlatStyle = FlatStyle.Flat,
            ForeColor = primary ? Color.FromArgb(15, 44, 37) : TextColor,
            BackColor = primary ? Accent : PanelColor,
            Margin = new Padding(0, 1, 5, 0),
            Size = new Size(39, 35),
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
            CancelWorkspaceCheck();
            definitionWork?.Cancel();
            diagnosticsTimer.Dispose();
            highlightTimer.Dispose();
            outputTimer.Dispose();
            recoveryTimer.Dispose();
            recoveryStore?.Dispose();
            Deactivate -= OnCommandHintDeactivated;
            HideInactiveCommandHint();
            inactiveCommandHintTimer.Dispose();
            inactiveCommandHint.Dispose();
            shortcuts.Dispose();
        }
        base.Dispose(disposing);
    }
}
