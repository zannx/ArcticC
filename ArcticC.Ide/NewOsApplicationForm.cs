using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class NewOsApplicationForm : Form
{
    private readonly TextBox nameInput;

    internal NewOsApplicationForm()
    {
        ProjectDialogStyle.Apply(this);
        Text = "Nova OS aplikacija";
        ClientSize = new Size(480, 176);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        const string label = "Ime aplikacije";
        nameInput = ProjectDialogStyle.Input(label);
        nameInput.MaxLength = FreestandingApplicationTemplate.MaximumTitleLength;
        Button create = ProjectDialogStyle.Button("Ustvari", primary: true);
        create.Dock = DockStyle.Right;
        create.DialogResult = DialogResult.OK;
        create.Enabled = false;
        nameInput.TextChanged += (_, _) => create.Enabled = ApplicationTitle.Length != 0;
        Button cancel = ProjectDialogStyle.Button("Prekliči");
        cancel.Dock = DockStyle.Left;
        cancel.DialogResult = DialogResult.Cancel;

        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        footer.Controls.Add(create);
        footer.Controls.Add(cancel);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 4,
        };
        content.RowStyles.Add(new(SizeType.Absolute, 24));
        content.RowStyles.Add(new(SizeType.Absolute, 32));
        content.RowStyles.Add(new(SizeType.Percent, 100));
        content.RowStyles.Add(new(SizeType.Absolute, 36));
        content.Controls.Add(ProjectDialogStyle.Label(label), 0, 0);
        content.Controls.Add(nameInput, 0, 1);
        content.Controls.Add(ProjectDialogStyle.Label("IDE pred ustvarjanjem shrani odprte spremembe v datotekah, ki jih dopolni."), 0, 2);
        content.Controls.Add(footer, 0, 3);
        Controls.Add(content);

        AcceptButton = create;
        CancelButton = cancel;
        ActiveControl = nameInput;
    }

    internal string ApplicationTitle => nameInput.Text.Trim();
}
