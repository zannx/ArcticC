using System.Text;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class BootImageInspectorDialog : Form
{
    private readonly string initialDirectory;
    private readonly CancellationTokenSource close = new();
    private readonly ImageSlot first = new("Odpri prvo sliko", "Rezultat prve slike");
    private readonly ImageSlot second = new("Odpri drugo sliko", "Rezultat druge slike");
    private readonly TextBox comparison = ReportBox("Primerjava slik");
    private readonly Font reportFont = new("Consolas", 10f);
    private bool resourcesDisposed;

    internal BootImageInspectorDialog(string directory, string? initialImage)
    {
        initialDirectory = directory;
        ProjectDialogStyle.Apply(this);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = "Analizator zagonskih slik";
        ClientSize = new Size(1030, 605);
        MinimumSize = new Size(720, 470);
        MaximizeBox = true;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Percent, 70));
        root.RowStyles.Add(new(SizeType.Absolute, 26));
        root.RowStyles.Add(new(SizeType.Percent, 30));
        root.RowStyles.Add(new(SizeType.Absolute, 40));

        var files = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        files.ColumnStyles.Add(new(SizeType.Percent, 50));
        files.ColumnStyles.Add(new(SizeType.Percent, 50));
        files.RowStyles.Add(new(SizeType.Percent, 100));
        files.Controls.Add(CreateSlot(first, "Prva slika", new Padding(0, 0, 6, 0)), 0, 0);
        files.Controls.Add(CreateSlot(second, "Druga slika", new Padding(6, 0, 0, 0)), 1, 0);
        root.Controls.Add(files, 0, 0);
        root.Controls.Add(ProjectDialogStyle.Label("Primerjava"), 0, 1);
        comparison.Font = reportFont;
        root.Controls.Add(comparison, 0, 2);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button dismiss = ProjectDialogStyle.Button("Zapri", width: 108, icon: IdeIcon.Close);
        dismiss.Dock = DockStyle.None;
        dismiss.Height = 32;
        dismiss.Margin = new Padding(0, 6, 0, 0);
        dismiss.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(dismiss);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        CancelButton = dismiss;
        RefreshComparison();

        Shown += async (_, _) =>
        {
            first.Open.Focus();
            if (initialImage is not null)
                await InspectAsync(first, initialImage);
        };
    }

    private Control CreateSlot(ImageSlot slot, string heading, Padding margin)
    {
        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = margin };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 36));
        pane.RowStyles.Add(new(SizeType.Percent, 100));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.Absolute, 163));
        header.Controls.Add(ProjectDialogStyle.Label(heading), 0, 0);
        slot.Open.Margin = new Padding(0, 0, 0, 5);
        slot.Open.Click += async (_, _) => await PickImageAsync(slot);
        header.Controls.Add(slot.Open, 1, 0);
        pane.Controls.Add(header, 0, 0);
        slot.Report.Font = reportFont;
        slot.Report.Text = "Izberi datoteko .bin ali .elf.";
        pane.Controls.Add(slot.Report, 0, 1);
        return pane;
    }

    private async Task PickImageAsync(ImageSlot slot)
    {
        using var picker = new OpenFileDialog
        {
            Title = slot.Open.Text,
            Filter = "Zagonske slike (*.bin;*.elf)|*.bin;*.elf|Vse datoteke (*.*)|*.*",
            InitialDirectory = slot.Path is { } path ? Path.GetDirectoryName(path) ?? initialDirectory : initialDirectory,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            await InspectAsync(slot, picker.FileName);
    }

    private async Task InspectAsync(ImageSlot slot, string path)
    {
        CancellationToken token = close.Token;
        slot.Path = path;
        slot.Result = null;
        slot.Open.Enabled = false;
        slot.Report.Text = $"Berem sliko …{Environment.NewLine}{path}";
        RefreshComparison();
        try
        {
            BootImageInspection result = await Task.Run(() => BootImageInspector.Inspect(path, token), token);
            if (!token.IsCancellationRequested)
            {
                slot.Result = result;
                slot.Report.Text = Describe(result);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidDataException || ProjectDialogStyle.IsProjectError(exception))
        {
            if (!token.IsCancellationRequested)
            {
                string heading = exception is InvalidDataException ? "Slika ni veljavna" : "Slike ni bilo mogoče prebrati";
                slot.Report.Text = $"{heading}{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}{exception.Message}";
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                slot.Open.Enabled = true;
                RefreshComparison();
            }
        }
    }

    private void RefreshComparison()
    {
        if (first.Result is not { } a || second.Result is not { } b)
        {
            comparison.Text = "Za primerjavo izberi dve veljavni sliki.";
            return;
        }

        var report = new StringBuilder();
        report.AppendLine($"Razlika velikosti: {b.FileSize - a.FileSize:+0;-0;0} B (druga − prva)");
        report.AppendLine($"SHA-256: {(string.Equals(a.Sha256, b.Sha256, StringComparison.OrdinalIgnoreCase) ? "enak" : "različen")}");
        report.AppendLine($"Format: {FormatName(a.Format)} → {FormatName(b.Format)}");
        report.AppendLine($"Vstopna točka: {Address(a.EntryAddress)} → {Address(b.EntryAddress)}");
        report.AppendLine($"Obsegi nalaganja (prva → druga):");
        for (int index = 0; index < Math.Max(a.LoadSegments.Count, b.LoadSegments.Count); index++)
        {
            string left = index < a.LoadSegments.Count ? DescribeRange(a.LoadSegments[index]) : "—";
            string right = index < b.LoadSegments.Count ? DescribeRange(b.LoadSegments[index]) : "—";
            report.AppendLine($"{index + 1}. {left} → {right}");
        }
        comparison.Text = report.ToString();
    }

    private static string Describe(BootImageInspection image)
    {
        var report = new StringBuilder();
        report.AppendLine(image.Path);
        report.AppendLine($"Format: {FormatName(image.Format)}");
        report.AppendLine("Arhitektura: x86 (32-bit)");
        report.AppendLine($"Velikost: {image.FileSize} B");
        report.AppendLine($"Vstopna točka: {Address(image.EntryAddress)}");
        report.AppendLine($"SHA-256: {image.Sha256}");
        report.AppendLine($"Glava Multiboot: odmik {Address((uint)image.MultibootHeaderOffset)}, zastavice {Address(image.MultibootFlags)}");
        if (image.Format == BootImageFormat.Elf)
            report.AppendLine($"Tabela odsekov ELF: {(image.HasSectionTable ? "prisotna" : "0 odsekov")}");
        if (image.Framebuffer is { } framebuffer)
            report.AppendLine($"Zahtevani framebuffer: {framebuffer.Width} × {framebuffer.Height}, {framebuffer.Depth} bitov, način {framebuffer.ModeType}");
        report.AppendLine("Obsegi nalaganja (konec je izključen):");
        foreach (BootImageLoadSegment segment in image.LoadSegments)
        {
            string permissions = $"{(segment.Readable ? 'R' : '-')}{(segment.Writable ? 'W' : '-')}{(segment.Executable ? 'X' : '-')}";
            report.AppendLine($"{DescribeRange(segment)}  {permissions}");
            report.AppendLine($"  Odmik v datoteki {Address((ulong)segment.FileOffset)}, {segment.FileSize} B v datoteki, {segment.MemorySize} B v pomnilniku");
        }
        return report.ToString();
    }

    private static string DescribeRange(BootImageLoadSegment segment) =>
        $"fizično {Address(segment.PhysicalAddress)}–{Address((ulong)segment.PhysicalAddress + segment.MemorySize)}, navidezno {Address(segment.VirtualAddress)}–{Address((ulong)segment.VirtualAddress + segment.MemorySize)}";

    private static string Address(ulong value) => $"0x{value:X8}";

    private static string FormatName(BootImageFormat format) => format == BootImageFormat.Elf
        ? "Multiboot v1 / ELF32 (.elf)" : "Multiboot v1 (.bin)";

    private static TextBox ReportBox(string name) => new()
    {
        AccessibleName = name, Dock = DockStyle.Fill, Multiline = true, WordWrap = false, ScrollBars = ScrollBars.Both,
        ReadOnly = true, BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
        BorderStyle = BorderStyle.FixedSingle, Margin = Padding.Empty,
    };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        close.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            close.Cancel();
            close.Dispose();
            reportFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ImageSlot(string action, string accessibleName)
    {
        internal Button Open { get; } = ProjectDialogStyle.Button(action, icon: IdeIcon.OpenFile, width: 163);
        internal TextBox Report { get; } = ReportBox(accessibleName);
        internal string? Path { get; set; }
        internal BootImageInspection? Result { get; set; }
    }
}
