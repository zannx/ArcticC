namespace ArcticC.Ide;

internal sealed class IdeRecoveryDialog : Form
{
    private readonly CheckedListBox drafts = new()
    {
        AccessibleName = "Neshranjeni osnutki",
        CheckOnClick = true,
        Dock = DockStyle.Fill,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        IntegralHeight = false,
        HorizontalScrollbar = true,
    };

    internal IEnumerable<IdeRecoveryCandidate> CheckedDrafts =>
        drafts.CheckedItems.Cast<DraftItem>().Select(item => item.Candidate);

    internal IdeRecoveryDialog(IReadOnlyList<IdeRecoveryCandidate> candidates)
    {
        ProjectDialogStyle.Apply(this);
        Text = "Obnovitev dela";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(640, 310);
        MinimumSize = new Size(470, 240);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 46));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 44));
        layout.Controls.Add(ProjectDialogStyle.Label("Najdeni so neshranjeni zavihki iz prejšnje seje. Izberi osnutke za obnovitev."), 0, 0);
        foreach (IdeRecoveryCandidate candidate in candidates)
            drafts.Items.Add(new DraftItem(candidate), true);
        layout.Controls.Add(drafts, 0, 1);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button restore = AddButton("Obnovi", IdeIcon.Refresh, primary: true);
        Button postpone = AddButton("Pozneje", null);
        Button discard = AddButton("Zavrzi", IdeIcon.Trash);
        restore.DialogResult = DialogResult.OK;
        postpone.DialogResult = DialogResult.Cancel;
        discard.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Izbrišem izbrane osnutke? Datoteke projekta ostanejo na disku.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                DialogResult = DialogResult.No;
        };
        drafts.ItemCheck += (_, e) =>
        {
            int checkedCount = drafts.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1);
            restore.Enabled = discard.Enabled = checkedCount > 0;
        };

        CancelButton = postpone;
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);
        ActiveControl = postpone;

        Button AddButton(string label, IdeIcon? icon, bool primary = false)
        {
            Button button = ProjectDialogStyle.Button(label, primary, icon: icon);
            button.Dock = DockStyle.None;
            button.Height = 32;
            button.Margin = new Padding(8, 8, 0, 0);
            footer.Controls.Add(button);
            return button;
        }
    }

    private sealed record DraftItem(IdeRecoveryCandidate Candidate)
    {
        public override string ToString() =>
            $"{Candidate.Snapshot.FilePath ?? Candidate.Snapshot.Name ?? "Brez naslova"} · {Candidate.LastWriteUtc.ToLocalTime():g}";
    }
}
