using System.Globalization;

namespace ArcticC.Ide;

internal sealed record ProjectSearchHit(string Path, string RelativePath, int Line, int Column, string Preview);

internal sealed record ProjectSearchOutput(IReadOnlyList<ProjectSearchHit> Hits, bool IsLimited, int SkippedFiles);

internal sealed class ProjectSearchDialog : Form
{
    private readonly TextBox query = ProjectDialogStyle.Input("Iskani niz");
    private readonly CheckBox matchCase = new()
    {
        Text = "Razlikuj velike in male črke",
        AutoSize = true,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 8),
    };
    private readonly Button searchButton = ProjectDialogStyle.Button("Išči", primary: true, icon: IdeIcon.Search);
    private readonly Button openButton = ProjectDialogStyle.Button("Odpri zadetek", icon: IdeIcon.OpenFile);
    private readonly Label summary = ProjectDialogStyle.Label("");
    private readonly ListView results = new()
    {
        AccessibleName = "Zadetki iskanja",
        View = View.Details,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        BorderStyle = BorderStyle.None,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        ShowItemToolTips = true,
    };
    private readonly Func<string, StringComparison, CancellationToken, ProjectSearchOutput> search;
    private CancellationTokenSource? activeSearch;

    internal ProjectSearchHit? SelectedHit { get; private set; }
    internal string SearchText => query.Text;
    internal StringComparison Comparison => matchCase.Checked ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    internal ProjectSearchDialog(string initialQuery, Func<string, StringComparison, CancellationToken, ProjectSearchOutput> search)
    {
        this.search = search;
        ProjectDialogStyle.Apply(this);
        Text = "Iskanje po projektu";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(800, 465);
        MinimumSize = new Size(570, 300);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 1,
            RowCount = 4,
        };
        content.RowStyles.Add(new(SizeType.AutoSize));
        content.RowStyles.Add(new(SizeType.AutoSize));
        content.RowStyles.Add(new(SizeType.Percent, 100));
        content.RowStyles.Add(new(SizeType.AutoSize));

        var input = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
        input.ColumnStyles.Add(new(SizeType.Percent, 100));
        input.ColumnStyles.Add(new(SizeType.Absolute, 90));
        query.PlaceholderText = "Besedilo v datotekah ArcticC";
        query.Text = initialQuery;
        query.Margin = new Padding(0, 2, 8, 0);
        searchButton.MinimumSize = new Size(0, 32);
        input.Controls.Add(query, 0, 0);
        input.Controls.Add(searchButton, 1, 0);

        results.Columns.Add("Datoteka");
        results.Columns.Add("Vrstica", -2, HorizontalAlignment.Right);
        results.Columns.Add("Stolpec", -2, HorizontalAlignment.Right);
        results.Columns.Add("Predogled");
        results.SizeChanged += (_, _) => ResizeColumns();
        results.SelectedIndexChanged += (_, _) => openButton.Enabled = results.SelectedItems.Count != 0;
        results.ItemActivate += (_, _) => AcceptResult();

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new(SizeType.Absolute, 148));
        summary.AutoEllipsis = true;
        summary.AccessibleRole = AccessibleRole.StatusBar;
        summary.Margin = new Padding(0, 0, 8, 0);
        openButton.MinimumSize = new Size(0, 32);
        footer.Controls.Add(summary, 0, 0);
        footer.Controls.Add(openButton, 1, 0);

        content.Controls.Add(input, 0, 0);
        content.Controls.Add(matchCase, 0, 1);
        content.Controls.Add(results, 0, 2);
        content.Controls.Add(footer, 0, 3);
        Controls.Add(content);

        AcceptButton = searchButton;
        searchButton.Click += async (_, _) => await SearchAsync();
        openButton.Click += (_, _) => AcceptResult();
        query.TextChanged += (_, _) => InvalidateResults();
        matchCase.CheckedChanged += (_, _) => InvalidateResults();
        Shown += (_, _) =>
        {
            ResizeColumns();
            query.Focus();
            query.SelectAll();
        };
        InvalidateResults();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        switch (keys)
        {
            case Keys.Escape:
                DialogResult = DialogResult.Cancel;
                return true;
            case Keys.Enter when results.Focused:
                AcceptResult();
                return true;
            case Keys.Down when query.Focused && results.Items.Count > 0:
                results.Focus();
                return true;
            default:
                return base.ProcessCmdKey(ref message, keys);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ResizeColumns();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CancelSearch();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            CancelSearch();
        base.Dispose(disposing);
    }

    private void ResizeColumns()
    {
        int positionWidth = LogicalToDeviceUnits(66);
        int pathWidth = Math.Clamp(results.ClientSize.Width / 3, LogicalToDeviceUnits(155), LogicalToDeviceUnits(310));
        results.Columns[0].Width = pathWidth;
        results.Columns[1].Width = positionWidth;
        results.Columns[2].Width = positionWidth;
        results.Columns[3].Width = Math.Max(LogicalToDeviceUnits(130), results.ClientSize.Width - pathWidth -
            2 * positionWidth - SystemInformation.VerticalScrollBarWidth - 3);
    }

    private void InvalidateResults()
    {
        CancelSearch();
        results.Items.Clear();
        openButton.Enabled = false;
        searchButton.Enabled = query.TextLength != 0;
        summary.Text = query.TextLength == 0 ? "Vnesi iskano besedilo." : "Pritisni Enter za iskanje.";
    }

    private async Task SearchAsync()
    {
        string text = SearchText;
        if (text.Length == 0)
            return;

        InvalidateResults();
        summary.Text = "Iščem po projektu …";
        StringComparison comparison = Comparison;
        using var cancellation = new CancellationTokenSource();
        activeSearch = cancellation;
        try
        {
            ProjectSearchOutput output = await Task.Run(() => search(text, comparison, cancellation.Token), cancellation.Token);
            if (ReferenceEquals(activeSearch, cancellation) && !IsDisposed && !Disposing)
                DisplayResults(output);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (ReferenceEquals(activeSearch, cancellation) && !IsDisposed && !Disposing)
                summary.Text = $"Iskanja ni bilo mogoče dokončati. {exception.Message}";
        }
        finally
        {
            if (ReferenceEquals(activeSearch, cancellation))
                activeSearch = null;
        }
    }

    private void DisplayResults(ProjectSearchOutput output)
    {
        results.BeginUpdate();
        try
        {
            foreach (ProjectSearchHit hit in output.Hits)
            {
                var item = new ListViewItem(hit.RelativePath) { Tag = hit, ToolTipText = hit.RelativePath + "\n" + hit.Preview };
                item.SubItems.Add(hit.Line.ToString(CultureInfo.CurrentCulture));
                item.SubItems.Add(hit.Column.ToString(CultureInfo.CurrentCulture));
                item.SubItems.Add(hit.Preview);
                results.Items.Add(item);
            }
            if (results.Items.Count != 0)
            {
                results.Items[0].Selected = true;
                results.Items[0].Focused = true;
            }
        }
        finally
        {
            results.EndUpdate();
        }

        summary.Text = $"Zadetki: {output.Hits.Count}";
        if (output.IsLimited)
            summary.Text += " · Dosežena je meja iskanja.";
        if (output.SkippedFiles != 0)
            summary.Text += $" · Preskočene datoteke: {output.SkippedFiles}.";
    }

    private void CancelSearch()
    {
        activeSearch?.Cancel();
        activeSearch = null;
    }

    private void AcceptResult()
    {
        if (results.SelectedItems.Count != 1 || results.SelectedItems[0].Tag is not ProjectSearchHit hit)
            return;

        SelectedHit = hit;
        DialogResult = DialogResult.OK;
    }
}
