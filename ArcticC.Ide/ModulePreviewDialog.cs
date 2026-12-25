using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed class ModulePreviewDialog : Form
{
    internal ModulePreviewDialog(string title, string root, ModulePlan plan)
    {
        ProjectDialogStyle.Apply(this);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = $"{title} — {plan.Name}";
        ClientSize = new Size(940, 545);
        MinimumSize = new Size(635, 355);

        var pane = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 5 };
        pane.ColumnStyles.Add(new(SizeType.Percent, 50));
        pane.ColumnStyles.Add(new(SizeType.Percent, 50));
        pane.RowStyles.Add(new(SizeType.Absolute, 30));
        pane.RowStyles.Add(new(SizeType.Absolute, 38));
        pane.RowStyles.Add(new(SizeType.Absolute, 25));
        pane.RowStyles.Add(new(SizeType.Percent, 100));
        pane.RowStyles.Add(new(SizeType.Absolute, 42));

        var summary = ProjectDialogStyle.Label($"{plan.Name}  →  {Path.GetRelativePath(root, plan.Target)}");
        pane.Controls.Add(summary, 0, 0);
        pane.SetColumnSpan(summary, 2);
        var files = new ComboBox
        {
            AccessibleName = "Spremenjene datoteke", DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text
        };
        files.Items.AddRange(plan.Changes.Select((c, i) =>
            $"{i + 1} / {plan.Changes.Count}    {Path.GetRelativePath(root, c.Path)}").ToArray());
        pane.Controls.Add(files, 0, 1);
        pane.SetColumnSpan(files, 2);

        var codeFont = new Font("Consolas", 10f);
        Disposed += (_, _) => codeFont.Dispose();
        TextBox Code(string label) => new()
        {
            AccessibleName = label, ReadOnly = true, Multiline = true, WordWrap = false, ScrollBars = ScrollBars.Both,
            Font = codeFont, Dock = DockStyle.Fill, BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
            HideSelection = false
        };
        var before = Code("Pred spremembo");
        var after = Code("Po spremembi");
        pane.Controls.Add(ProjectDialogStyle.Label(before.AccessibleName!), 0, 2);
        pane.Controls.Add(ProjectDialogStyle.Label(after.AccessibleName!), 1, 2);
        pane.Controls.Add(before, 0, 3);
        pane.Controls.Add(after, 1, 3);
        files.SelectedIndexChanged += (_, _) =>
        {
            if (files.SelectedIndex < 0)
                return;
            ModuleChange change = plan.Changes[files.SelectedIndex];
            int start = 0;
            while (start < change.Before.Length && start < change.After.Length && change.Before[start] == change.After[start])
                start++;
            foreach (TextBox box in new[] { before, after })
            {
                string text = box == before ? change.Before : change.After;
                box.Text = text.ReplaceLineEndings();
                int offset = Math.Min(box.TextLength, text[..start].ReplaceLineEndings().Length);
                box.Select(offset, Math.Min(1, box.TextLength - offset));
                box.ScrollToCaret();
            }
        };
        Shown += (_, _) => files.SelectedIndex = 0;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button apply = ProjectDialogStyle.Button("Uporabi v zavihkih", primary: true, width: 176);
        Button cancel = ProjectDialogStyle.Button("Prekliči", width: 94);
        foreach (var button in new[] { apply, cancel })
        {
            button.Dock = DockStyle.None;
            button.Height = 32;
            buttons.Controls.Add(button);
        }
        apply.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        pane.Controls.Add(ProjectDialogStyle.Label("Brez zapisa na disk."), 0, 4);
        pane.Controls.Add(buttons, 1, 4);
        Controls.Add(pane);
    }
}
