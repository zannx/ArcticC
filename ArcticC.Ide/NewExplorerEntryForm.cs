using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class NewExplorerEntryForm : Form
{
    private readonly TextBox nameInput;
    private readonly Label error = ProjectDialogStyle.Message(string.Empty);

    internal NewExplorerEntryForm(string directory, bool isFolder, string? sourcePath = null)
    {
        ProjectDialogStyle.Apply(this);
        bool isRename = sourcePath is not null;
        Text = (isRename, isFolder) switch
        {
            (true, true) => "Preimenuj mapo",
            (true, false) => "Preimenuj datoteko",
            (false, true) => "Nova mapa",
            _ => "Nova datoteka",
        };
        ClientSize = new Size(510, isFolder ? 238 : 262);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        string nameLabel = isFolder ? "Ime mape" : "Ime datoteke";
        nameInput = ProjectDialogStyle.Input(nameLabel);
        if (sourcePath is not null)
        {
            string currentName = Path.GetFileName(sourcePath);
            nameInput.Text = currentName;
            int selectionLength = isFolder ? currentName.Length : Path.GetFileNameWithoutExtension(currentName).Length;
            Shown += (_, _) => nameInput.Select(0, selectionLength);
        }
        var target = ProjectDialogStyle.Input("Ciljna mapa");
        target.ReadOnly = true;
        target.TabStop = false;
        target.Text = directory;
        error.AutoEllipsis = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 7,
        };
        layout.RowStyles.Add(new(SizeType.Absolute, 23));
        layout.RowStyles.Add(new(SizeType.Absolute, 32));
        layout.RowStyles.Add(new(SizeType.Absolute, 23));
        layout.RowStyles.Add(new(SizeType.Absolute, 30));
        layout.RowStyles.Add(new(SizeType.Absolute, isFolder ? 0 : 24));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 36));
        layout.Controls.Add(ProjectDialogStyle.Label(nameLabel), 0, 0);
        layout.Controls.Add(nameInput, 0, 1);
        layout.Controls.Add(ProjectDialogStyle.Label("Ciljna mapa"), 0, 2);
        layout.Controls.Add(target, 0, 3);
        if (!isFolder)
        {
            string extension = string.Equals(Path.GetExtension(sourcePath), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase)
                ? ProjectWorkspace.LayoutExtension : ".arcticc";
            layout.Controls.Add(ProjectDialogStyle.Label($"Končnico {extension} IDE doda samodejno."), 0, 4);
        }
        layout.Controls.Add(error, 0, 5);

        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        Button apply = ProjectDialogStyle.Button(isRename ? "Preimenuj" : "Ustvari", primary: true);
        apply.Dock = DockStyle.Right;
        apply.Click += (_, _) => ApplyChange(directory, isFolder, sourcePath);
        Button cancel = ProjectDialogStyle.Button("Prekliči");
        cancel.Dock = DockStyle.Left;
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(apply);
        footer.Controls.Add(cancel);
        layout.Controls.Add(footer, 0, 6);
        Controls.Add(layout);

        AcceptButton = apply;
        CancelButton = cancel;
        ActiveControl = nameInput;
    }

    internal string? ResultPath { get; private set; }

    private void ApplyChange(string directory, bool isFolder, string? sourcePath)
    {
        try
        {
            if (sourcePath is not null)
                ResultPath = ProjectEntries.Rename(sourcePath, nameInput.Text, isFolder);
            else
                ResultPath = isFolder ? ProjectEntries.CreateFolder(directory, nameInput.Text)
                    : ProjectEntries.CreateSourceFile(directory, nameInput.Text);
            DialogResult = DialogResult.OK;
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception))
        {
            error.Text = exception.Message;
            nameInput.Focus();
        }
    }
}
