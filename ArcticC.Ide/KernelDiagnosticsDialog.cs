using System.ComponentModel;
using System.Text;
using System.Text.Json;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed class KernelDiagnosticsDialog : Form
{
    private readonly string? projectRoot;
    private readonly string initialDirectory;
    private readonly Func<bool> prepare;
    private readonly Button run = ProjectDialogStyle.Button("Zaženi diagnostiko", icon: IdeIcon.Run, width: 168);
    private readonly Button open = ProjectDialogStyle.Button("Odpri poročilo", icon: IdeIcon.OpenFile, width: 139);
    private readonly Button source = ProjectDialogStyle.Button("Odpri izvorno vrstico", icon: IdeIcon.Definition, width: 184);
    private readonly Button stop = ProjectDialogStyle.Button("Ustavi", icon: IdeIcon.Stop, width: 91);
    private readonly Label status = ProjectDialogStyle.Label("");
    private readonly TextBox reportPath = ReadOnlyBox("Pot poročila");
    private readonly TextBox details = ReadOnlyBox("Podrobnosti diagnostike", multiline: true);
    private readonly ComboBox filter = new()
    {
        AccessibleName = "Nivo dnevnika", DropDownStyle = ComboBoxStyle.DropDownList, Width = 125,
    };
    private readonly List<FreestandingDiagnosticLog> liveLogs = [];
    private CancellationTokenSource? operation;
    private bool closeAfterWork;
    private FreestandingDiagnosticReport? report;
    private FreestandingDiagnosticLocation? resolved;
    private string? resolutionMessage;

    internal FreestandingDiagnosticLocation? SelectedLocation { get; private set; }

    internal KernelDiagnosticsDialog(string? projectRoot, string initialDirectory, Func<bool> prepare)
    {
        this.projectRoot = projectRoot;
        this.initialDirectory = initialDirectory;
        this.prepare = prepare;
        ProjectDialogStyle.Apply(this);
        Text = "Diagnostika jedra";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(840, 535);
        MinimumSize = new Size(630, 400);
        status.AccessibleName = "Stanje diagnostike";
        status.Text = projectRoot is null ? "Odpri shranjeno poročilo." : "Pripravljen na zajem zagona v QEMU.";
        status.AutoEllipsis = true;

        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new(12) };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 39));
        pane.RowStyles.Add(new(SizeType.Absolute, 29));
        pane.RowStyles.Add(new(SizeType.Absolute, 29));
        pane.RowStyles.Add(new(SizeType.Absolute, 33));
        pane.RowStyles.Add(new(SizeType.Percent, 100));

        var commands = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
        Button[] buttons = [run, open, source, stop];
        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = buttons[i];
            button.Margin = new Padding(0, 0, 5, 6);
            commands.ColumnStyles.Add(new(SizeType.Absolute, button.Width + 5));
            commands.Controls.Add(button, i, 0);
        }
        commands.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.Controls.Add(commands, 0, 0);
        pane.Controls.Add(status, 0, 1);
        pane.Controls.Add(reportPath, 0, 2);

        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        filters.Controls.Add(ProjectDialogStyle.Label("Nivo dnevnika"));
        filter.Items.AddRange(["Vsi nivoji", "INFO", "WARN", "ERROR"]);
        filter.SelectedIndex = 0;
        filters.Controls.Add(filter);
        pane.Controls.Add(filters, 0, 3);
        pane.Controls.Add(details, 0, 4);
        Controls.Add(pane);

        run.Click += async (_, _) => await RunAsync();
        open.Click += async (_, _) => await OpenAsync();
        stop.Click += (_, _) => operation?.Cancel();
        source.Click += (_, _) =>
        {
            if (resolved is null)
                return;
            SelectedLocation = resolved;
            DialogResult = DialogResult.OK;
        };
        filter.SelectedIndexChanged += (_, _) => Render();
        RefreshControls();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            closeAfterWork = true;
            operation.Cancel();
        }
        base.OnFormClosing(e);
    }

    private async Task RunAsync()
    {
        if (projectRoot is not { } root || operation is not null || !prepare())
            return;

        await UseAsync("Gradim jedro in pripravljam QEMU …", async cancellation =>
        {
            string directory = Directory.CreateDirectory(DiagnosticsDirectory()).FullName;
            var progress = new Progress<FreestandingDiagnosticLog>(log =>
            {
                if (!ReferenceEquals(operation, cancellation) || report is not null)
                    return;
                liveLogs.Add(log);
                if (VisibleLog(log))
                    details.AppendText(FormatLog(log) + Environment.NewLine);
            });
            FreestandingDiagnosticReport captured = await FreestandingDiagnosticCapture.RunAsync(root, directory,
                progress, cancellation.Token);
            await DisplayAsync(captured, cancellation.Token);
        });
    }

    private async Task OpenAsync()
    {
        string directory = DiagnosticsDirectory();
        using var picker = new OpenFileDialog
        {
            Title = "Odpri poročilo diagnostike", Filter = "Poročilo diagnostike (report.json)|report.json|JSON (*.json)|*.json",
            InitialDirectory = Directory.Exists(directory) ? directory : initialDirectory,
            CheckFileExists = true, RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;
        await UseAsync("Preverjam poročilo …", async cancellation =>
        {
            FreestandingDiagnosticReport loaded = await FreestandingDiagnosticReports.OpenAsync(picker.FileName, cancellation.Token);
            await DisplayAsync(loaded, cancellation.Token);
        });
    }

    private async Task UseAsync(string state, Func<CancellationTokenSource, Task> action)
    {
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        report = null;
        resolved = null;
        resolutionMessage = null;
        liveLogs.Clear();
        reportPath.Clear();
        details.Clear();
        status.Text = state;
        RefreshControls();

        try { await action(cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = "Diagnostika je ustavljena.";
        }
        catch (Exception exception) when (IsDiagnosticError(exception))
        {
            status.Text = "Diagnostika ni uspela.";
            details.Text = exception.Message;
        }
        finally
        {
            operation = null;
            RefreshControls();
            if (closeAfterWork)
                Close();
        }
    }

    private async Task DisplayAsync(FreestandingDiagnosticReport current, CancellationToken token)
    {
        report = current;
        reportPath.Text = current.ReportPath;
        status.Text = OutcomeText(current.Evidence.Outcome);
        if (current.Evidence.Fault is not null && !token.IsCancellationRequested)
        {
            try { resolved = await FreestandingDiagnosticReports.ResolveAsync(current, token); }
            catch (Exception exception) when (IsDiagnosticError(exception))
            {
                resolutionMessage = exception.Message;
            }
        }
        Render();
    }

    private void Render()
    {
        var output = new StringBuilder();
        if (report is { } current)
        {
            FreestandingDiagnosticEvidence evidence = current.Evidence;
            output.AppendLine(OutcomeText(evidence.Outcome));
            output.AppendLine(evidence.Detail);
            output.AppendLine($"Slika SHA-256 {current.ImageSha256}");
            output.AppendLine($"Simboli SHA-256 {current.SymbolSha256}");
            if (evidence.Fault is { } fault)
            {
                output.AppendLine($"{FaultName(fault.Vector)} · vektor {fault.Vector} · koda 0x{fault.ErrorCode:X8}");
                output.AppendLine($"EIP 0x{fault.InstructionPointer:X8}    ESP 0x{fault.StackPointer:X8}    EFLAGS 0x{fault.Flags:X8}");
            }
            if (resolved is { } location)
                output.AppendLine($"{Path.GetFileName(location.Path)}:{location.Line} · {location.Function}");
            if (resolutionMessage is not null)
                output.AppendLine(resolutionMessage);
            if (evidence.ExitCode is { } code)
                output.AppendLine($"Izhod QEMU {code}");
            if (evidence.SerialTruncated)
                output.AppendLine("Serijski zapis je dosegel omejitev zajema.");
            output.AppendLine();
            foreach (FreestandingDiagnosticLog log in evidence.Logs.Where(VisibleLog))
                output.AppendLine(FormatLog(log));
        }
        else
        {
            foreach (FreestandingDiagnosticLog log in liveLogs.Where(VisibleLog))
                output.AppendLine(FormatLog(log));
        }
        details.Text = output.ToString();
    }

    private bool VisibleLog(FreestandingDiagnosticLog log) => filter.SelectedIndex is 0 or -1 ||
        filter.SelectedIndex == (int)log.Level + 1;

    private static string FormatLog(FreestandingDiagnosticLog log) =>
        $"{log.GuestTicks} tick · {log.Level.ToString().ToUpperInvariant()} · {SingleLine(log.Category)} · {SingleLine(log.Message)}";

    private static string SingleLine(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    private static string OutcomeText(FreestandingDiagnosticOutcome outcome) => outcome switch
    {
        FreestandingDiagnosticOutcome.GuestFault => "Izjema jedra",
        FreestandingDiagnosticOutcome.TimedOut => "Iztek časa",
        FreestandingDiagnosticOutcome.EmulatorExited => "QEMU se je končal",
        FreestandingDiagnosticOutcome.Cancelled => "Diagnostika je ustavljena",
        FreestandingDiagnosticOutcome.GuestReady => "Grafični vmesnik je pripravljen",
        _ => outcome.ToString(),
    };

    private static string FaultName(int vector) => vector switch
    {
        0 => "#DE", 3 => "#BP", 6 => "#UD", 8 => "#DF", 12 => "#SS", 13 => "#GP", 14 => "#PF",
        _ => "Izjema x86",
    };

    private void RefreshControls()
    {
        bool busy = operation is not null;
        run.Enabled = !busy && projectRoot is not null;
        open.Enabled = !busy;
        source.Enabled = !busy && resolved is not null;
        stop.Enabled = busy;
    }

    private static string DiagnosticsDirectory()
    {
        string path = Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(path, "ArcticC", "diagnostics");
    }

    private static bool IsDiagnosticError(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or
        InvalidOperationException or ArgumentException or NativeCompilationException or ProjectManifestException or LanguageException or
        Win32Exception or TimeoutException or JsonException or NotSupportedException;

    private static TextBox ReadOnlyBox(string name, bool multiline = false) => new()
    {
        AccessibleName = name, ReadOnly = true, Dock = DockStyle.Fill, Multiline = multiline, WordWrap = multiline,
        ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
        BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text, BorderStyle = BorderStyle.FixedSingle,
    };
}
