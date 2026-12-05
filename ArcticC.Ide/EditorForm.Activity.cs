using System.Globalization;
using System.Text;
using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed record IdeProblem(string Source, string Message, SourceSpan? Span = null);

internal sealed partial class EditorForm
{
    private const int OperationProblemLimit = 500;
    private const string OutputTruncatedMarker = "\n[Izpis je skrajšan.]\n";
    private const string BuildProblemSource = "Gradnja";
    private const string DebugProblemSource = "Razhroščevanje";
    private const string TestProblemSource = "Testi";
    private const string PreviewProblemSource = "Predogled";
    private readonly TabControl activityTabs = new() { Dock = DockStyle.Fill, AccessibleName = "Dejavnosti projekta" };
    private readonly TabPage outputPage = new("Izpis") { BackColor = PanelColor };
    private readonly TabPage problemsPage = new("Težave") { BackColor = PanelColor };
    private readonly TabPage testsPage = new("Testi") { BackColor = PanelColor };
    private readonly ListView problemList = CreateActivityList("Seznam težav");
    private readonly ListView testList = CreateActivityList("Rezultati testov");
    private readonly Button openProblemButton = ProjectDialogStyle.Button("Odpri mesto", icon: IdeIcon.Definition);
    private readonly Button openTestButton = ProjectDialogStyle.Button("Odpri test", icon: IdeIcon.Definition);
    private readonly Button runSelectedTestButton = ProjectDialogStyle.Button("Zaženi izbrani test", width: 146, icon: IdeIcon.Run);
    private readonly Button rerunFailedTestsButton = ProjectDialogStyle.Button("Ponovi neuspele", width: 136, icon: IdeIcon.Refresh);
    private readonly Label workspaceProblemStatus = ProjectDialogStyle.Label("Preveri projekt za pregled težav.");
    private readonly Label testSummary = ProjectDialogStyle.Label("Zaženi teste projekta.");
    private readonly TextBox testDetails = new()
    {
        AccessibleName = "Podrobnosti izbranega testa", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        BackColor = Color.FromArgb(14, 21, 32), ForeColor = TextColor, ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.None, Margin = new Padding(0, 5, 0, 0),
    };
    private readonly List<IdeProblem> operationProblems = [];
    private IReadOnlyList<IdeProblem> workspaceProblems = [];
    private IdeProblem? editorProblem;
    private bool problemListNeedsRefresh;
    private int retainedTestLogLength;

    private enum OutputChannel { Program, Build, Debug, Tests, Preview }

    private sealed record OutputChoice(OutputChannel Channel, string Label);
    private sealed record TestRow(string Path, bool Passed, SourceSpan? FailureSpan, string Details, int LogLength, IdeProblem? Problem);

    private sealed class OutputHistory
    {
        internal StringBuilder Text { get; } = new();
        internal bool Truncated { get; set; }
    }

    private readonly Dictionary<OutputChannel, OutputHistory> outputHistory = [];
    private readonly ComboBox outputSelector = new()
    {
        AccessibleName = "Vir izpisa", DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(OutputChoice.Label),
        Width = 160, BackColor = PanelColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat,
    };
    private readonly TextBox outputFilter = ProjectDialogStyle.Input("Filtriraj besedilo izpisa");
    private readonly Button clearOutputFilter = ProjectDialogStyle.Button(string.Empty, width: 31, icon: IdeIcon.Close);
    private readonly Label outputFilterStatus = ProjectDialogStyle.Label("");
    private OutputChannel visibleOutputChannel;
    private int displayedOutputLength;
    private bool displayedOutputTruncated;
    private string filteredOutput = string.Empty;

    private Control CreateActivityPane()
    {
        outputPage.Controls.Add(CreateConsolePane());
        problemsPage.Controls.Add(CreateProblemsPane());
        testsPage.Controls.Add(CreateTestsPane());
        previewPage.Controls.Add(CreatePreviewPane());
        performancePage.Controls.Add(CreatePerformancePane());
        activityTabs.TabPages.AddRange([outputPage, problemsPage, testsPage, previewPage, performancePage]);
        activityTabs.SelectedIndexChanged += (_, _) =>
        {
            if (activityTabs.SelectedTab == problemsPage && problemListNeedsRefresh)
                RefreshProblemList();
        };
        return activityTabs;
    }

    private Control CreateOutputSelector()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(6, 2, 6, 1),
            ColumnCount = 4, RowCount = 1,
        };
        header.ColumnStyles.Add(new(SizeType.Absolute, 164));
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.Absolute, 36));
        header.ColumnStyles.Add(new(SizeType.Absolute, 152));
        outputSelector.Dock = DockStyle.Fill;
        outputSelector.Margin = new Padding(0, 0, 6, 0);
        outputSelector.Items.AddRange([
            new OutputChoice(OutputChannel.Program, "Program"), new OutputChoice(OutputChannel.Build, "Gradnja"),
            new OutputChoice(OutputChannel.Debug, "Razhroščevanje"), new OutputChoice(OutputChannel.Tests, "Testi"),
            new OutputChoice(OutputChannel.Preview, "Predogled"),
        ]);
        outputSelector.SelectedIndex = 0;
        outputSelector.SelectedIndexChanged += (_, _) =>
        {
            if (outputSelector.SelectedItem is OutputChoice choice)
            {
                visibleOutputChannel = choice.Channel;
                RenderSelectedOutput();
            }
        };
        outputFilter.Dock = DockStyle.Fill;
        outputFilter.Margin = new Padding(0, 0, 6, 0);
        outputFilter.PlaceholderText = "Filtriraj besedilo";
        outputFilter.TextChanged += (_, _) =>
        {
            clearOutputFilter.Enabled = outputFilter.TextLength != 0;
            RenderSelectedOutput();
        };
        outputFilter.KeyDown += (_, args) =>
        {
            if (args.KeyData != Keys.Escape || outputFilter.TextLength == 0)
                return;
            outputFilter.Clear();
            args.SuppressKeyPress = true;
        };
        clearOutputFilter.AccessibleName = "Počisti filter izpisa";
        clearOutputFilter.Enabled = false;
        clearOutputFilter.Margin = new Padding(0, 0, 5, 0);
        clearOutputFilter.Click += (_, _) =>
        {
            outputFilter.Clear();
            outputFilter.Focus();
        };
        shortcuts.SetToolTip(clearOutputFilter, "Počisti filter izpisa (Esc)");
        outputFilterStatus.AccessibleName = "Stanje filtra izpisa";
        outputFilterStatus.AccessibleRole = AccessibleRole.StatusBar;
        outputFilterStatus.AutoEllipsis = true;
        header.Controls.Add(outputSelector, 0, 0);
        header.Controls.Add(outputFilter, 1, 0);
        header.Controls.Add(clearOutputFilter, 2, 0);
        header.Controls.Add(outputFilterStatus, 3, 0);
        return header;
    }

    private Control CreateProblemsPane()
    {
        problemList.Columns.Add("Vir", 112);
        problemList.Columns.Add("Datoteka", 182);
        problemList.Columns.Add("Vrstica", 52, HorizontalAlignment.Right);
        problemList.Columns.Add("Stolpec", 56, HorizontalAlignment.Right);
        ResizeActivityMessageColumn(problemList);
        problemList.ItemActivate += (_, _) => OpenSelectedProblem();
        problemList.SelectedIndexChanged += (_, _) => UpdateActivityControls();
        openProblemButton.Click += (_, _) => OpenSelectedProblem();

        Button check = ProjectDialogStyle.Button("Preveri projekt", width: 140, icon: IdeIcon.Refresh);
        check.Click += (_, _) => _ = CheckWorkspaceAsync();
        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(4), ColumnCount = 1, RowCount = 2 };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 33));
        pane.RowStyles.Add(new(SizeType.Percent, 100));
        pane.Controls.Add(CreateActivityHeader(workspaceProblemStatus, [check, openProblemButton]), 0, 0);
        pane.Controls.Add(problemList, 0, 1);
        return pane;
    }

    private Control CreateTestsPane()
    {
        testList.Columns.Add("Izid", 96);
        testList.Columns.Add("Datoteka", 222);
        ResizeActivityMessageColumn(testList);
        testList.ItemActivate += (_, _) => OpenSelectedTest();
        testList.SelectedIndexChanged += (_, _) =>
        {
            testDetails.Text = SelectedTag<TestRow>(testList)?.Details ?? "";
            UpdateActivityControls();
        };
        openTestButton.Click += (_, _) => OpenSelectedTest();
        runSelectedTestButton.Click += (_, _) => _ = RunProjectTestsAsync(TestRunScope.Selected);
        rerunFailedTestsButton.Click += (_, _) => _ = RunProjectTestsAsync(TestRunScope.Failed);

        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(4), ColumnCount = 1, RowCount = 3 };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 33));
        pane.RowStyles.Add(new(SizeType.Percent, 65));
        pane.RowStyles.Add(new(SizeType.Percent, 35));
        pane.Controls.Add(CreateActivityHeader(testSummary, [openTestButton, runSelectedTestButton, rerunFailedTestsButton]), 0, 0);
        pane.Controls.Add(testList, 0, 1);
        pane.Controls.Add(testDetails, 0, 2);
        return pane;
    }

    private static Control CreateActivityHeader(Label label, Button[] actions)
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = actions.Length + 1, Margin = new Padding(0, 0, 0, 3) };
        foreach (Button button in actions)
            header.ColumnStyles.Add(new(SizeType.Absolute, button.Width + 6));
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < actions.Length; i++)
        {
            actions[i].Margin = new Padding(0, 0, 6, 0);
            header.Controls.Add(actions[i], i, 0);
        }
        label.AutoEllipsis = true;
        label.AccessibleRole = AccessibleRole.StatusBar;
        header.Controls.Add(label, actions.Length, 0);
        return header;
    }

    private static ListView CreateActivityList(string name) => new()
    {
        AccessibleName = name, View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true,
        MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true,
        BackColor = Color.FromArgb(14, 21, 32), ForeColor = TextColor, BorderStyle = BorderStyle.None, Margin = Padding.Empty,
    };

    private static void ResizeActivityMessageColumn(ListView list)
    {
        ColumnHeader message = list.Columns.Add("Sporočilo", 240);
        list.SizeChanged += (_, _) => message.Width = Math.Max(170, list.ClientSize.Width -
            list.Columns.Cast<ColumnHeader>().Where(column => column != message).Sum(column => column.Width) -
            SystemInformation.VerticalScrollBarWidth - 3);
    }

    private void ShowProblemsPane() => activityTabs.SelectedTab = problemsPage;

    private void ShowTestsPane() => activityTabs.SelectedTab = testsPage;

    private void SetWorkspaceProblems(IReadOnlyList<IdeProblem> problems, string? summary = null)
    {
        workspaceProblems = problems;
        workspaceProblemStatus.Text = summary ?? $"Najdene težave: {problems.Count}";
        RequestProblemRefresh();
    }

    private void SetEditorProblem(IdeProblem? problem)
    {
        if (editorProblem == problem)
            return;
        editorProblem = problem;
        RequestProblemRefresh();
    }

    private void ClearOperationProblems(string source)
    {
        if (operationProblems.RemoveAll(problem => problem.Source == source) != 0)
            RequestProblemRefresh();
    }

    private IdeProblem ReportOperationProblem(string source, string message, SourceSpan? span = null)
    {
        if (operationProblems.Count == OperationProblemLimit)
            operationProblems.RemoveAt(0);
        var problem = new IdeProblem(source, message, span);
        operationProblems.Add(problem);
        RequestProblemRefresh();
        return problem;
    }

    private void ReportLanguageProblem(string origin, OutputChannel channel, LanguageException exception, string sourcePath)
    {
        SourceSpan span = exception.Span with { FilePath = exception.Span.FilePath ?? sourcePath };
        QueueOutput(channel, $"{span.FilePath}:{span.Line}:{span.Column} · {exception.Message}{Environment.NewLine}");
        ReportOperationProblem(origin, exception.Message, span);
    }

    private void ReportToolProblem(string origin, OutputChannel channel, Exception exception)
    {
        QueueOutput(channel, exception.Message + Environment.NewLine);
        ReportOperationProblem(origin, exception.Message);
    }

    private void RequestProblemRefresh()
    {
        problemListNeedsRefresh = true;
        if (activityTabs.SelectedTab == problemsPage)
            RefreshProblemList();
    }

    private void RefreshProblemList()
    {
        problemListNeedsRefresh = false;
        IdeProblem? selected = SelectedTag<IdeProblem>(problemList);
        var seen = new HashSet<IdeProblem>();
        problemList.BeginUpdate();
        try
        {
            problemList.Items.Clear();
            IEnumerable<IdeProblem> live = editorProblem is null ? [] : [editorProblem];
            foreach (IdeProblem problem in live.Concat(workspaceProblems).Concat(operationProblems))
            {
                if (!seen.Add(problem))
                    continue;
                var row = new ListViewItem(problem.Source) { Tag = problem, ToolTipText = problem.Message };
                row.SubItems.Add(DisplayActivityPath(problem.Span?.FilePath));
                row.SubItems.Add(problem.Span?.Line.ToString(CultureInfo.CurrentCulture) ?? "");
                row.SubItems.Add(problem.Span?.Column.ToString(CultureInfo.CurrentCulture) ?? "");
                row.SubItems.Add(FirstActivityLine(problem.Message));
                problemList.Items.Add(row);
                if (problem == selected)
                    row.Selected = true;
            }
        }
        finally
        {
            problemList.EndUpdate();
        }
        UpdateActivityControls();
    }

    private void OpenSelectedProblem()
    {
        if (SelectedTag<IdeProblem>(problemList)?.Span is { } span)
            NavigateToSourceLocation(span, 0, activeDocument, showMarkupSource: true);
    }

    private void BeginTestResults(TestRunScope scope)
    {
        if (scope == TestRunScope.All)
        {
            ClearOperationProblems(TestProblemSource);
            ClearProgramOutput(OutputChannel.Tests, showOutput: false);
            testList.Items.Clear();
            testDetails.Clear();
            retainedTestLogLength = 0;
        }
        testSummary.Text = scope switch
        {
            TestRunScope.Selected => "Ponovni zagon izbranega testa …",
            TestRunScope.Failed => "Ponovni zagon neuspelih testov …",
            _ => "Testiranje …",
        };
        if (scope != TestRunScope.All)
            QueueOutput(OutputChannel.Tests, Environment.NewLine + testSummary.Text + Environment.NewLine);
        ShowTestsPane();
    }

    private void AddTestResult(string path, IdeTestResult result, bool replacingPrevious)
    {
        ListViewItem? row = replacingPrevious ? testList.Items[path] : null;
        if (row?.Tag is TestRow previous)
        {
            retainedTestLogLength -= previous.LogLength;
            if (previous.Problem is { } oldProblem && operationProblems.RemoveAll(problem => ReferenceEquals(problem, oldProblem)) != 0)
                RequestProblemRefresh();
        }

        int logLength = Math.Min(ProjectTestLogLimit - retainedTestLogLength, result.Output.Length);
        const string logLimitReached = "[Dosežena je omejitev izpisa preizkusov.]";
        string log = logLength == result.Output.Length ? result.Output :
            logLength == 0 ? logLimitReached : result.Output[..logLength] + "\n" + logLimitReached;
        retainedTestLogLength += logLength;
        string? failure = result.FailureMessage;
        string details = string.IsNullOrEmpty(failure) ? log : failure + Environment.NewLine + log;
        IdeProblem? problem = result.Passed ? null : ReportOperationProblem(TestProblemSource, failure ?? "Test ni uspel.",
            result.FailureSpan ?? new SourceSpan(1, 1) { FilePath = path });
        var current = new TestRow(path, result.Passed, result.FailureSpan, details, logLength, problem);
        string state = result.Passed ? "Uspel" : "Neuspel";
        string message = failure is null ? "" : FirstActivityLine(failure);
        if (row is null)
        {
            row = new ListViewItem([state, DisplayActivityPath(path), message]) { Name = path, Tag = current, ToolTipText = path };
            testList.Items.Add(row);
            if (testList.Items.Count == 1)
                row.Selected = true;
        }
        else
        {
            row.Tag = current;
            row.Text = state;
            row.SubItems[2].Text = message;
            if (row.Selected)
                testDetails.Text = details;
        }

        QueueOutput(OutputChannel.Tests, $"{row.Text} · {DisplayActivityPath(path)}{Environment.NewLine}");
        if (details.Length > 0)
            QueueOutput(OutputChannel.Tests, details + Environment.NewLine);
        if (visibleOutputChannel == OutputChannel.Tests)
            FlushOutput();
    }

    private void FinishTestResults(string summary)
    {
        testSummary.Text = summary;
        QueueOutput(OutputChannel.Tests, summary + Environment.NewLine);
        FlushOutput();
    }

    private void OpenSelectedTest()
    {
        if (SelectedTag<TestRow>(testList) is { } test)
            NavigateToSourceLocation(test.FailureSpan ?? new SourceSpan(1, 1) { FilePath = test.Path }, 0, activeDocument);
    }

    private void UpdateActivityControls()
    {
        TestRow? selectedTest = SelectedTag<TestRow>(testList);
        bool canRerun = CanStartProgram && (workspaceProjectRoot ?? explorer.RootPath) is not null;
        openProblemButton.Enabled = !IsDocumentLocked && SelectedTag<IdeProblem>(problemList)?.Span is not null;
        openTestButton.Enabled = !IsDocumentLocked && selectedTest is not null;
        runSelectedTestButton.Enabled = canRerun && selectedTest is not null;
        rerunFailedTestsButton.Enabled = canRerun && testList.Items.Cast<ListViewItem>().Any(item => item.Tag is TestRow { Passed: false });
    }

    private void ResetWorkspaceActivity()
    {
        CancelWorkspaceCheck();
        operationProblems.Clear();
        SetWorkspaceProblems([], "Preveri projekt za pregled težav.");
        testList.Items.Clear();
        testDetails.Clear();
        retainedTestLogLength = 0;
        testSummary.Text = "Zaženi teste projekta.";
        lock (outputLock)
            outputHistory.Clear();
        RenderSelectedOutput();
        ResetPreviewPane();
    }

    private static T? SelectedTag<T>(ListView list) where T : class =>
        list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as T : null;

    private string DisplayActivityPath(string? path)
    {
        if (path is null)
            return "";
        string? root = workspaceProjectRoot ?? explorer.RootPath;
        return root is not null && Path.IsPathFullyQualified(path) && ProjectEntries.ContainsPath(root, path, isFolder: true)
            ? Path.GetRelativePath(root, path) : path;
    }

    private static string FirstActivityLine(string message)
    {
        int newline = message.AsSpan().IndexOfAny('\r', '\n');
        return newline < 0 ? message : message[..newline];
    }

    private void QueueOutput(string chunk) => QueueOutput(OutputChannel.Program, chunk);

    private void QueueOutput(OutputChannel channel, string chunk)
    {
        lock (outputLock)
        {
            if (!outputHistory.TryGetValue(channel, out OutputHistory? history))
                outputHistory[channel] = history = new();
            if (history.Truncated)
                return;

            int count = Math.Min(chunk.Length, OutputLimit - history.Text.Length);
            history.Text.Append(chunk.AsSpan(0, count));
            history.Truncated = count < chunk.Length;
        }
    }

    private void ClearProgramOutput(OutputChannel channel = OutputChannel.Program, bool showOutput = true)
    {
        lock (outputLock)
            outputHistory.Remove(channel);
        if (!showOutput)
        {
            if (channel == visibleOutputChannel)
                RenderSelectedOutput();
            return;
        }
        if (visibleOutputChannel == channel)
            RenderSelectedOutput();
        else
            SelectOutputChannel(channel);
        consoleInput.Clear();
        activityTabs.SelectedTab = outputPage;
    }

    private void SelectOutputChannel(OutputChannel channel) =>
        outputSelector.SelectedItem = outputSelector.Items.Cast<OutputChoice>().First(choice => choice.Channel == channel);

    private void RenderSelectedOutput()
    {
        displayedOutputLength = 0;
        displayedOutputTruncated = false;
        filteredOutput = string.Empty;
        console.Clear();
        outputFilterStatus.Text = outputFilter.TextLength == 0 ? "" : "Ni zadetkov.";
        FlushOutput();
    }

    private void FlushOutput()
    {
        string filter = outputFilter.Text;
        string text;
        bool truncated;
        lock (outputLock)
        {
            if (!outputHistory.TryGetValue(visibleOutputChannel, out OutputHistory? history) ||
                (history.Text.Length == displayedOutputLength && history.Truncated == displayedOutputTruncated))
                return;
            text = filter.Length == 0
                ? history.Text.ToString(displayedOutputLength, history.Text.Length - displayedOutputLength)
                : history.Text.ToString();
            displayedOutputLength = history.Text.Length;
            truncated = history.Truncated;
            displayedOutputTruncated = truncated;
        }

        string marker = truncated ? OutputTruncatedMarker : string.Empty;
        if (filter.Length == 0)
        {
            console.AppendText(text + marker);
            outputFilterStatus.Text = truncated ? "Izpis je skrajšan." : "";
            return;
        }

        IdeOutputFilterResult result = IdeOutputFilter.Apply(text, filter);
        string rendered = result.Text + marker;
        if (rendered.StartsWith(filteredOutput, StringComparison.Ordinal))
        {
            if (rendered.Length != filteredOutput.Length)
                console.AppendText(rendered[filteredOutput.Length..]);
        }
        else
        {
            console.Text = rendered;
        }

        filteredOutput = rendered;
        string matches = result.MatchingLines == 0 ? "Ni zadetkov." : $"Zadetki: {result.MatchingLines}";
        outputFilterStatus.Text = truncated ? matches + " · Izpis je skrajšan." : matches;
    }
}
