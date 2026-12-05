using System.Text;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed class SymbolRenameDialog : Form
{
    private readonly TextBox name = ProjectDialogStyle.Input("Novo ime simbola");
    private readonly TextBox after = PreviewBox("Koda po preimenovanju");
    private readonly Label summary = ProjectDialogStyle.Message(string.Empty);
    private readonly Button apply = ProjectDialogStyle.Button("Uporabi preimenovanje", primary: true, width: 185, icon: IdeIcon.Rename);
    private readonly Button preview = ProjectDialogStyle.Button("Pripravi predogled", width: 156, icon: IdeIcon.Search);
    private readonly CancellationTokenSource closed = new();
    private readonly Font codeFont = new("Consolas", 10f);
    private bool resourcesDisposed;

    internal string? UpdatedSource { get; private set; }
    internal int UpdatedSelection { get; private set; }
    internal int UpdatedSelectionLength { get; private set; }

    internal SymbolRenameDialog(string source, string? path, int caret, bool freestanding)
    {
        ProjectDialogStyle.Apply(this);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = "Preimenuj simbol";
        ClientSize = new Size(850, 495);
        MinimumSize = new Size(575, 340);

        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
        pane.ColumnStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 26));
        pane.RowStyles.Add(new(SizeType.Absolute, 32));
        pane.RowStyles.Add(new(SizeType.Absolute, 36));
        pane.RowStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 36));
        pane.Controls.Add(ProjectDialogStyle.Label("Novo ime"), 0, 0);
        name.MaxLength = 256;
        pane.Controls.Add(name, 0, 1);
        pane.Controls.Add(summary, 0, 2);

        var comparison = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
        comparison.ColumnStyles.Add(new(SizeType.Percent, 50));
        comparison.ColumnStyles.Add(new(SizeType.Percent, 50));
        comparison.RowStyles.Add(new(SizeType.Absolute, 24));
        comparison.RowStyles.Add(new(SizeType.Percent, 100));
        var before = PreviewBox("Koda pred preimenovanjem");
        before.Font = after.Font = codeFont;
        before.Text = source;
        comparison.Controls.Add(ProjectDialogStyle.Label("Pred spremembo"), 0, 0);
        comparison.Controls.Add(ProjectDialogStyle.Label("Po spremembi"), 1, 0);
        comparison.Controls.Add(before, 0, 1);
        comparison.Controls.Add(after, 1, 1);
        pane.Controls.Add(comparison, 0, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button cancel = ProjectDialogStyle.Button("Prekliči", width: 99, icon: IdeIcon.Close);
        foreach (Button button in new[] { apply, preview, cancel })
        {
            button.Dock = DockStyle.None;
            button.Height = 30;
            button.Margin = new Padding(7, 0, 0, 0);
            actions.Controls.Add(button);
        }
        pane.Controls.Add(actions, 0, 4);
        Controls.Add(pane);
        apply.Enabled = false;
        cancel.DialogResult = DialogResult.Cancel;
        AcceptButton = preview;
        CancelButton = cancel;
        apply.Click += (_, _) => DialogResult = DialogResult.OK;
        Shown += (_, _) => name.Focus();
        name.TextChanged += (_, _) =>
        {
            UpdatedSource = null;
            apply.Enabled = false;
            after.Clear();
            summary.Text = "";
        };

        preview.Click += async (_, _) =>
        {
            string requested = name.Text.Trim();
            CancellationToken token = closed.Token;
            preview.Enabled = false;
            apply.Enabled = false;
            summary.Text = "Preverjam povezave klicev …";
            try
            {
                SourceRenameResult result = await Task.Run(() => SourceNavigation.PlanRename(source, path, caret, requested, freestanding, token), token);
                if (token.IsCancellationRequested || requested != name.Text.Trim())
                    return;
                if (result.Plan is not { } plan)
                {
                    summary.Text = result.RejectionReason ?? "Preimenovanja ni mogoče varno izvesti.";
                    return;
                }

                UpdatedSource = ApplyEdits(plan);
                UpdatedSelection = plan.Edits.First(edit => edit.Span == plan.Definition.Span).Offset;
                UpdatedSelection += plan.Edits.TakeWhile(edit => edit.Offset < UpdatedSelection)
                    .Sum(edit => edit.Replacement.Length - edit.Length);
                UpdatedSelectionLength = plan.NewName.Length;
                after.Text = UpdatedSource;
                after.Select(UpdatedSelection, UpdatedSelectionLength);
                after.ScrollToCaret();
                summary.Text = $"{plan.OriginalName} → {plan.NewName} · sprememb {plan.Edits.Count}";
                apply.Enabled = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (!token.IsCancellationRequested)
                    preview.Enabled = true;
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            closed.Cancel();
            closed.Dispose();
            codeFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private static TextBox PreviewBox(string label) => new()
    {
        AccessibleName = label, Multiline = true, WordWrap = false, ScrollBars = ScrollBars.Both, ReadOnly = true,
        Dock = DockStyle.Fill, BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
    };

    private static string ApplyEdits(SourceRenamePlan plan)
    {
        var result = new StringBuilder(plan.SourceText.Length);
        int cursor = 0;
        foreach (SourceRenameEdit edit in plan.Edits)
        {
            result.Append(plan.SourceText, cursor, edit.Offset - cursor);
            result.Append(edit.Replacement);
            cursor = edit.Offset + edit.Length;
        }
        return result.Append(plan.SourceText, cursor, plan.SourceText.Length - cursor).ToString();
    }
}
