namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly TabPage performancePage = new("Zmogljivost") { BackColor = PanelColor };
    private readonly ListView performanceList = CreateActivityList("Meritve lokalnih procesov");
    private readonly Label performanceSummary = ProjectDialogStyle.Label("Zaženi program ali predogled za meritev.");

    private Control CreatePerformancePane()
    {
        performanceList.Columns.Add("Proces", 170);
        performanceList.Columns.Add("PID", 65, HorizontalAlignment.Right);
        performanceList.Columns.Add("Trajanje", 94, HorizontalAlignment.Right);
        performanceList.Columns.Add("Čas CPU", 94, HorizontalAlignment.Right);
        performanceList.Columns.Add("Največ RAM-a", 110, HorizontalAlignment.Right);
        performanceList.Columns.Add("Projekt", 184);
        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(4), ColumnCount = 1, RowCount = 2 };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 26));
        pane.RowStyles.Add(new(SizeType.Percent, 100));
        pane.Controls.Add(performanceSummary, 0, 0);
        pane.Controls.Add(performanceList, 0, 1);
        return pane;
    }

    private void RecordProcessMeasurement(string label, string? projectRoot, ProcessRunMeasurement measurement)
    {
        if (Disposing || IsDisposed)
            return;

        string project = projectRoot is null ? "Samostojna datoteka" : Path.GetFileName(Path.TrimEndingDirectorySeparator(projectRoot));
        string memory = measurement.PeakWorkingSet is long peak ? $"{peak / (1024d * 1024):0.0} MiB" : "—";
        performanceList.Items.Insert(0, new ListViewItem([
            label, measurement.ProcessId.ToString(), FormatDuration(measurement.Elapsed),
            measurement.CpuTime is TimeSpan cpu ? FormatDuration(cpu) : "—", memory, project,
        ]));
        if (performanceList.Items.Count > 24)
            performanceList.Items.RemoveAt(24);
        performanceSummary.Text = "Zadnje meritve gostiteljskih procesov v tem oknu IDE-ja.";

        static string FormatDuration(TimeSpan time) => time.TotalSeconds >= 1 ? $"{time.TotalSeconds:0.00} s" : $"{time.TotalMilliseconds:0.0} ms";
    }
}
