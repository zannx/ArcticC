using System.Globalization;
using System.Text.RegularExpressions;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed record ProjectSearchRequest(string Query, bool MatchCase, bool UseRegex, string Include, string Exclude, string? Replacement);

internal sealed record ProjectSearchHit(string Path, string RelativePath, int Line, int Column, int Offset,
    string MatchText, string Preview, string? ReplacementText, string? ReplacementPreview, string SourceFingerprint);

internal sealed record ProjectSearchChange(string RelativePath, int FirstLine, int LastLine,
    IReadOnlyList<LineDiffRow> Diff, IReadOnlyList<ProjectSearchHit> Hits);

internal sealed record ProjectSearchOutput(IReadOnlyList<ProjectSearchHit> Hits, bool IsLimited, int SkippedFiles)
{
    internal IReadOnlyList<ProjectSearchChange> Changes { get; init; } = [];
}

internal sealed class ProjectSearchDialog : Form
{
    private const int MaximumDetailLines = 500;
    private const int MaximumDetailCharacters = 128 * 1024;
    private static readonly Color RemovedLineColor = Color.FromArgb(255, 171, 177);
    private static readonly Color AddedLineColor = Color.FromArgb(133, 219, 193);
    private readonly TextBox query = ProjectDialogStyle.Input("Iskani niz");
    private readonly TextBox include = ProjectDialogStyle.Input("Vključi datoteke");
    private readonly TextBox exclude = ProjectDialogStyle.Input("Izključi datoteke");
    private readonly TextBox replacement = ProjectDialogStyle.Input("Zamenjaj z");
    private readonly CheckBox matchCase = Option("Razlikuj velike in male črke");
    private readonly CheckBox regex = Option("Regex");
    private readonly CheckBox replaceMode = Option("Predogled zamenjav");
    private readonly Button searchButton = ProjectDialogStyle.Button("Išči", primary: true, icon: IdeIcon.Search);
    private readonly Button openButton = ProjectDialogStyle.Button("Odpri zadetek", icon: IdeIcon.OpenFile);
    private readonly Button applyButton = ProjectDialogStyle.Button("Uporabi izbrane", icon: IdeIcon.Rename);
    private readonly Label summary = ProjectDialogStyle.Label(string.Empty);
    private readonly ColumnHeader replacementColumn = new() { Text = "Po zamenjavi" };
    private readonly ToolTip help = new();
    private readonly TableLayoutPanel replacementField;
    private readonly TableLayoutPanel resultView = new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 2,
    };
    private readonly Font diffFont = new("Consolas", 10f);
    private readonly RichTextBox diffDetails = new()
    {
        AccessibleName = "Razlike po vrsticah", Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0),
        ReadOnly = true, WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false,
        BorderStyle = BorderStyle.None, BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
    };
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
    private readonly Func<ProjectSearchRequest, CancellationToken, ProjectSearchOutput> search;
    private CancellationTokenSource? activeSearch;
    private ProjectSearchChange? shownChange;
    private bool batchSelection;

    internal ProjectSearchHit? SelectedHit { get; private set; }
    internal IReadOnlyList<ProjectSearchHit> SelectedReplacements { get; private set; } = [];
    internal ProjectSearchRequest? CompletedRequest { get; private set; }

    internal ProjectSearchDialog(string initialQuery, Func<ProjectSearchRequest, CancellationToken, ProjectSearchOutput> search)
    {
        this.search = search;
        ProjectDialogStyle.Apply(this);
        Text = "Iskanje po projektu";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(880, 550);
        MinimumSize = new Size(635, 405);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 1,
            RowCount = 7,
        };
        content.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int row = 0; row < 4; row++)
            content.RowStyles.Add(new(SizeType.AutoSize));
        content.RowStyles.Add(new(SizeType.Percent, 100));
        content.RowStyles.Add(new(SizeType.Absolute, 41));
        content.RowStyles.Add(new(SizeType.AutoSize));

        var input = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
        input.ColumnStyles.Add(new(SizeType.Percent, 100));
        input.ColumnStyles.Add(new(SizeType.Absolute, 163));
        query.Text = initialQuery;
        query.Margin = new Padding(0, 2, 8, 0);
        searchButton.MinimumSize = new Size(0, 32);
        input.Controls.Add(query, 0, 0);
        input.Controls.Add(searchButton, 1, 0);

        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        options.Controls.Add(matchCase);
        options.Controls.Add(regex);
        options.Controls.Add(replaceMode);
        help.SetToolTip(regex, ".NET regex. Znaka ^ in $ označujeta začetek in konec vrstice.");

        var filters = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        filters.ColumnStyles.Add(new(SizeType.Percent, 50));
        filters.ColumnStyles.Add(new(SizeType.Percent, 50));
        include.PlaceholderText = "**/*.arcticc; **/*.arcticui";
        exclude.PlaceholderText = "**/generated/**; **/*.test.arcticc";
        TableLayoutPanel includeField = Field(include, "Vključi datoteke");
        includeField.Margin = new Padding(0, 0, 8, 8);
        filters.Controls.Add(includeField, 0, 0);
        filters.Controls.Add(Field(exclude, "Izključi datoteke"), 1, 0);
        replacementField = Field(replacement, "Zamenjaj z");
        const string filterHelp = "Vzorci se ujemajo s potmi glede na koren projekta. Več vzorcev loči s podpičjem.";
        help.SetToolTip(include, filterHelp);
        help.SetToolTip(exclude, filterHelp);

        results.Columns.Add("Datoteka");
        results.Columns.Add("Vrstica", -2, HorizontalAlignment.Right);
        results.Columns.Add("Stolpec", -2, HorizontalAlignment.Right);
        results.Columns.Add("Predogled");
        results.SizeChanged += (_, _) => ResizeColumns();
        results.SelectedIndexChanged += (_, _) =>
        {
            if (!batchSelection)
                UpdateActions();
        };
        results.ItemActivate += (_, _) => AcceptResult();
        diffDetails.Font = diffFont;
        resultView.ColumnStyles.Add(new(SizeType.Percent, 100));
        resultView.RowStyles.Add(new(SizeType.Percent, 100));
        resultView.RowStyles.Add(new(SizeType.Absolute, 0));
        resultView.Controls.Add(results, 0, 0);
        resultView.Controls.Add(diffDetails, 0, 1);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty,
            FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
        };
        foreach (Button button in new[] { applyButton, openButton })
        {
            button.Dock = DockStyle.None;
            button.Size = new Size(148, 32);
            button.Margin = new Padding(8, 0, 0, 0);
            footer.Controls.Add(button);
        }
        help.SetToolTip(applyButton, "Uporabi izbrane zamenjave v odprtih zavihkih. Shraniš jih z običajnim ukazom za shranjevanje.");
        summary.AutoEllipsis = true;
        summary.AccessibleRole = AccessibleRole.StatusBar;
        summary.TextChanged += (_, _) => help.SetToolTip(summary, summary.Text);

        content.Controls.Add(input, 0, 0);
        content.Controls.Add(options, 0, 1);
        content.Controls.Add(filters, 0, 2);
        content.Controls.Add(replacementField, 0, 3);
        content.Controls.Add(resultView, 0, 4);
        content.Controls.Add(summary, 0, 5);
        content.Controls.Add(footer, 0, 6);
        Controls.Add(content);

        AcceptButton = searchButton;
        searchButton.Click += async (_, _) => await SearchAsync();
        openButton.Click += (_, _) => AcceptResult();
        applyButton.Click += (_, _) => AcceptReplacements();
        foreach (TextBox field in new[] { query, include, exclude, replacement })
            field.TextChanged += (_, _) => InvalidateResults();
        matchCase.CheckedChanged += (_, _) => InvalidateResults();
        regex.CheckedChanged += (_, _) => UpdateSearchMode();
        replaceMode.CheckedChanged += (_, _) => UpdateSearchMode();
        Shown += (_, _) =>
        {
            ResizeColumns();
            query.Focus();
            query.SelectAll();
        };
        UpdateSearchMode();
    }

    private static CheckBox Option(string text) => new()
    {
        Text = text, AutoSize = true, Margin = new Padding(0, 0, 16, 8),
    };

    private static TableLayoutPanel Field(TextBox input, string label)
    {
        var field = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 0, 8) };
        field.ColumnStyles.Add(new(SizeType.Percent, 100));
        field.RowStyles.Add(new(SizeType.Absolute, 24));
        field.RowStyles.Add(new(SizeType.AutoSize));
        field.Controls.Add(ProjectDialogStyle.Label(label), 0, 0);
        field.Controls.Add(input, 0, 1);
        return field;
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
            case Keys.Control | Keys.A when results.Focused && replaceMode.Checked:
                SelectAllChanges();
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
        {
            CancelSearch();
            help.Dispose();
            diffFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ResizeColumns()
    {
        if (results.Columns.Count < 4)
            return;

        int lineWidth = LogicalToDeviceUnits(replaceMode.Checked ? 80 : 60);
        int nextWidth = LogicalToDeviceUnits(replaceMode.Checked ? 88 : 60);
        int pathWidth = Math.Clamp(results.ClientSize.Width / 3, LogicalToDeviceUnits(150), LogicalToDeviceUnits(265));
        int freeWidth = results.ClientSize.Width - pathWidth - lineWidth - nextWidth - SystemInformation.VerticalScrollBarWidth - 3;
        int previewWidth = replaceMode.Checked ? freeWidth / 2 : freeWidth;
        results.Columns[0].Width = pathWidth;
        results.Columns[1].Width = lineWidth;
        results.Columns[2].Width = nextWidth;
        results.Columns[3].Width = Math.Max(LogicalToDeviceUnits(130), previewWidth);
        if (results.Columns.Contains(replacementColumn))
            replacementColumn.Width = Math.Max(LogicalToDeviceUnits(130), freeWidth - previewWidth);
    }

    private void UpdateSearchMode()
    {
        bool replacing = replaceMode.Checked;
        query.PlaceholderText = regex.Checked ? "Regularni izraz" : "Besedilo v datotekah ArcticC";
        replacementField.Visible = replacing;
        replacement.PlaceholderText = regex.Checked ? "$0, $1 ali $$" : "Prazno polje odstrani zadetek";
        help.SetToolTip(replacement, regex.Checked
            ? "$0 vstavi celoten zadetek, $1 prvo zajeto skupino, $$ znak $. Prazno polje odstrani zadetek."
            : "Prazno polje odstrani zadetek.");
        searchButton.Text = replacing ? "Pripravi predogled" : "Išči";
        applyButton.Visible = replacing;
        results.MultiSelect = replacing;
        help.SetToolTip(results, replacing ? "Za izbiro več vrstic uporabi Ctrl ali Shift. Ctrl+A izbere vse spremembe." : null);
        results.Columns[1].Text = replacing ? "Vrstice" : "Vrstica";
        results.Columns[2].Text = replacing ? "Zamenjave" : "Stolpec";
        results.Columns[3].Text = replacing ? "Pred zamenjavo" : "Predogled";
        diffDetails.Visible = replacing;
        resultView.RowStyles[0].Height = replacing ? 49 : 100;
        resultView.RowStyles[1].SizeType = replacing ? SizeType.Percent : SizeType.Absolute;
        resultView.RowStyles[1].Height = replacing ? 51 : 0;
        bool hasReplacementColumn = results.Columns.Contains(replacementColumn);
        if (replacing && !hasReplacementColumn)
            results.Columns.Add(replacementColumn);
        else if (!replacing && hasReplacementColumn)
            results.Columns.Remove(replacementColumn);
        ResizeColumns();
        InvalidateResults();
    }

    private void InvalidateResults()
    {
        CancelSearch();
        CompletedRequest = null;
        results.Items.Clear();
        UpdateActions();
        searchButton.Enabled = query.TextLength != 0;
        summary.Text = query.TextLength == 0 ? "Vnesi iskano besedilo ali vzorec." :
            replaceMode.Checked ? "Pripravi predogled, nato označi želene vrstice." : "Pritisni Enter za iskanje.";
    }

    private async Task SearchAsync()
    {
        if (query.TextLength == 0)
            return;

        var request = new ProjectSearchRequest(query.Text, matchCase.Checked, regex.Checked, include.Text, exclude.Text,
            replaceMode.Checked ? replacement.Text : null);
        InvalidateResults();
        summary.Text = request.Replacement is null ? "Iščem po projektu …" : "Pripravljam predogled zamenjav …";
        searchButton.Enabled = false;
        using var cancellation = new CancellationTokenSource();
        activeSearch = cancellation;
        try
        {
            ProjectSearchOutput output = await Task.Run(() => search(request, cancellation.Token), cancellation.Token);
            if (IsCurrentSearch(cancellation))
            {
                CompletedRequest = request;
                DisplayResults(output);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (RegexMatchTimeoutException)
        {
            if (IsCurrentSearch(cancellation))
                summary.Text = "Regularni izraz je presegel časovno omejitev. Poenostavi vzorec ali zoži obseg iskanja.";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (IsCurrentSearch(cancellation))
                summary.Text = $"Iskanja ni bilo mogoče dokončati. {exception.Message}";
        }
        finally
        {
            if (IsCurrentSearch(cancellation))
            {
                activeSearch = null;
                searchButton.Enabled = query.TextLength != 0;
            }
        }
    }

    private bool IsCurrentSearch(CancellationTokenSource cancellation) =>
        ReferenceEquals(activeSearch, cancellation) && !IsDisposed && !Disposing;

    private void DisplayResults(ProjectSearchOutput output)
    {
        bool replacing = CompletedRequest?.Replacement is not null;
        results.BeginUpdate();
        try
        {
            if (replacing)
            {
                foreach (ProjectSearchChange change in output.Changes)
                    results.Items.Add(CreateChangeItem(change));
            }
            else
            {
                foreach (ProjectSearchHit hit in output.Hits)
                    results.Items.Add(CreateHitItem(hit));
            }
            if (results.Items.Count != 0)
            {
                results.Items[0].Focused = true;
                if (!replacing)
                    results.Items[0].Selected = true;
            }
        }
        finally
        {
            results.EndUpdate();
        }

        summary.Text = replacing ? $"Spremembe: {output.Changes.Count}" : $"Zadetki: {output.Hits.Count}";
        if (output.IsLimited)
            summary.Text += " · Dosežena je meja iskanja.";
        if (output.SkippedFiles != 0)
            summary.Text += $" · Preskočene datoteke: {output.SkippedFiles}.";
        if (replacing && output.Changes.Count != 0)
            summary.Text += " · Označi vrstice za zamenjavo. Spremembe ostanejo v zavihkih do shranjevanja.";
        UpdateActions();
    }

    private static ListViewItem CreateHitItem(ProjectSearchHit hit)
    {
        var item = new ListViewItem(hit.RelativePath) { Tag = hit, ToolTipText = hit.RelativePath + "\n" + hit.Preview };
        item.SubItems.Add(FormatLineNumber(hit.Line));
        item.SubItems.Add(FormatLineNumber(hit.Column));
        item.SubItems.Add(hit.Preview);
        return item;
    }

    private static ListViewItem CreateChangeItem(ProjectSearchChange change)
    {
        string first = FormatLineNumber(change.FirstLine);
        string lines = change.FirstLine == change.LastLine ? first : first + "–" + FormatLineNumber(change.LastLine);
        string before = ChangeSummary(change.Diff, "remove");
        string after = ChangeSummary(change.Diff, "add");
        var item = new ListViewItem(change.RelativePath)
        {
            Tag = change, ToolTipText = $"{change.RelativePath} · {lines}\n− {before}\n+ {after}",
        };
        item.SubItems.Add(lines);
        item.SubItems.Add(FormatLineNumber(change.Hits.Count));
        item.SubItems.Add(before);
        item.SubItems.Add(after);
        return item;
    }

    private static string ChangeSummary(IReadOnlyList<LineDiffRow> rows, string kind)
    {
        using IEnumerator<LineDiffRow> matches = rows.Where(row => row.Kind == kind).GetEnumerator();
        if (!matches.MoveNext())
            return string.Empty;
        string first = DisplayText(matches.Current.Text, 140);
        return matches.MoveNext() ? first + " …" : first;
    }

    private static string DisplayText(string text, int limit)
    {
        if (text.Length > limit)
        {
            int cut = limit - 1;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
                cut--;
            text = text[..cut] + "…";
        }
        return text.Replace('\0', '␀');
    }

    private static string FormatLineNumber(int? value) => value?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;

    private void SelectAllChanges()
    {
        batchSelection = true;
        results.BeginUpdate();
        try
        {
            foreach (ListViewItem item in results.Items)
                item.Selected = true;
        }
        finally
        {
            batchSelection = false;
            results.EndUpdate();
        }
        UpdateActions();
    }

    private void UpdateActions()
    {
        openButton.Enabled = results.SelectedItems.Count == 1 && FirstHit(results.SelectedItems[0]) is not null;
        applyButton.Enabled = CompletedRequest?.Replacement is not null && results.SelectedItems.Count > 0 &&
            results.SelectedItems.Cast<ListViewItem>().All(item => item.Tag is ProjectSearchChange change && change.Hits.Count != 0);
        ShowLineDiff();
    }

    private void ShowLineDiff()
    {
        ProjectSearchChange? change = CompletedRequest?.Replacement is null || results.Items.Count == 0 ? null :
            ActiveChangeItem().Tag as ProjectSearchChange;
        if (ReferenceEquals(shownChange, change))
            return;
        shownChange = change;
        diffDetails.Clear();
        if (change is null)
            return;

        int shownLines = 0;
        int shownCharacters = 0;
        bool more = false;
        foreach (LineDiffRow row in change.Diff)
        {
            if (shownLines == MaximumDetailLines || shownCharacters >= MaximumDetailCharacters - 40)
            {
                more = true;
                break;
            }

            var (sign, color) = row.Kind switch
            {
                "remove" => ('−', RemovedLineColor),
                "add" => ('+', AddedLineColor),
                _ => (' ', ProjectDialogStyle.Text),
            };
            string prefix = $"{FormatLineNumber(row.OldLine),6} {FormatLineNumber(row.NewLine),6}  {sign}  ";
            int remaining = MaximumDetailCharacters - shownCharacters - prefix.Length - 1;
            string line = DisplayText(row.Text, remaining);
            diffDetails.SelectionColor = color;
            diffDetails.AppendText(prefix + line + "\n");
            shownLines++;
            shownCharacters += prefix.Length + line.Length + 1;
            more |= row.Text.Length > remaining;
        }
        if (more)
        {
            diffDetails.SelectionColor = ProjectDialogStyle.Muted;
            diffDetails.AppendText("… Prikaz te skupine je skrajšan.");
        }
        diffDetails.Select(0, 0);
        diffDetails.ScrollToCaret();
    }

    private ListViewItem ActiveChangeItem() => results.FocusedItem is { Selected: true } focused ? focused :
        results.SelectedItems.Count != 0 ? results.SelectedItems[0] : results.Items[0];

    private static ProjectSearchHit? FirstHit(ListViewItem item) => item.Tag switch
    {
        ProjectSearchHit hit => hit,
        ProjectSearchChange change => change.Hits.FirstOrDefault(),
        _ => null,
    };

    private void CancelSearch()
    {
        activeSearch?.Cancel();
        activeSearch = null;
    }

    private void AcceptResult()
    {
        if (results.SelectedItems.Count != 1 || FirstHit(results.SelectedItems[0]) is not { } hit)
            return;

        SelectedHit = hit;
        DialogResult = DialogResult.OK;
    }

    private void AcceptReplacements()
    {
        if (!applyButton.Enabled)
            return;

        SelectedReplacements = results.SelectedItems.Cast<ListViewItem>().SelectMany(item => ((ProjectSearchChange)item.Tag!).Hits).ToArray();
        DialogResult = DialogResult.OK;
    }
}
