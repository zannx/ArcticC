using System.Text;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class ApplicationInstallForm : Form
{
    private readonly TextBox id = ProjectDialogStyle.Input("ID aplikacije");
    private readonly TextBox name = ProjectDialogStyle.Input("Prikazno ime");
    private readonly TextBox version = ProjectDialogStyle.Input("Različica");
    private readonly Label error = ProjectDialogStyle.Message(string.Empty);
    private readonly ComboBox icon = new()
    {
        AccessibleName = "Ikona aplikacije",
        Dock = DockStyle.Top,
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
    };

    internal string InstallId { get; private set; } = string.Empty;
    internal ProcessPackageMetadata? Metadata { get; private set; }

    internal ApplicationInstallForm(string source)
    {
        ProjectDialogStyle.Apply(this);
        Text = "Namesti aplikacijo v QEMU";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(510, 304);

        string stem = Path.GetFileNameWithoutExtension(source);
        string slug = new(stem.Normalize(NormalizationForm.FormD).ToLowerInvariant()
            .Where(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-').Take(32).ToArray());
        id.Text = ProcessPackage.IsInstallId(slug) ? slug : string.Empty;
        id.MaxLength = 32;
        name.Text = ReadTitle(source) ?? stem;
        version.Text = "1.0";
        version.MaxLength = 24;
        icon.Items.AddRange(["Aplikacija", "Števec", "Orodje", "Dokument"]);
        icon.SelectedIndex = 0;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 2 };
        layout.ColumnStyles.Add(new(SizeType.Absolute, 145));
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        AddField("ID aplikacije", id);
        AddField("Prikazno ime", name);
        AddField("Različica", version);
        AddField("Ikona", icon);
        Label hint = ProjectDialogStyle.Label("Uporabi isti ID za posodobitev nameščene aplikacije.");
        AddWideRow(hint, 32);
        AddWideRow(error, 39);

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 104));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 186));
        Button cancel = ProjectDialogStyle.Button("Prekliči");
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Margin = new Padding(0, 0, 8, 0);
        Button install = ProjectDialogStyle.Button("Namesti ali posodobi", primary: true);
        install.Click += (_, _) => ConfirmInstall();
        actions.Controls.Add(cancel, 1, 0);
        actions.Controls.Add(install, 2, 0);
        AddWideRow(actions, 35);
        Controls.Add(layout);
        AcceptButton = install;
        CancelButton = cancel;

        void AddField(string label, Control input)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new(SizeType.Absolute, 38));
            layout.Controls.Add(ProjectDialogStyle.Label(label), 0, row);
            input.Margin = new Padding(0, 6, 0, 0);
            layout.Controls.Add(input, 1, row);
        }

        void AddWideRow(Control control, int height)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new(SizeType.Absolute, height));
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }
    }

    private void ConfirmInstall()
    {
        string identifier = id.Text.Trim();
        string title = name.Text.Trim();
        string release = version.Text.Trim();
        if (!ProcessPackage.IsInstallId(identifier))
        {
            error.Text = "Vnesi ID iz malih črk a–z, številk, vezaja ali podčrtaja.";
            id.Focus();
            return;
        }
        if (string.IsNullOrEmpty(title) || title.Any(char.IsControl) || Encoding.UTF8.GetByteCount(title) > 48)
        {
            error.Text = "Ime mora biti dolgo od 1 do 48 bajtov v UTF-8.";
            name.Focus();
            return;
        }
        if (release.Length == 0 || !release.All(ProcessPackageMetadata.IsVersionCharacter))
        {
            error.Text = "Za različico uporabi črke a–z, številke ali znake ._+-.";
            version.Focus();
            return;
        }
        InstallId = identifier;
        Metadata = new(title, release, (byte)icon.SelectedIndex);
        DialogResult = DialogResult.OK;
    }

    private static string? ReadTitle(string source)
    {
        string path = ProcessWindowLayout.SidecarPath(source);
        if (!File.Exists(path))
            return null;
        try { return VisualMarkup.Load(path).Root.Text; }
        catch (Exception exception) when (exception is VisualMarkupException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
