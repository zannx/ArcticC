using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class ProjectStartForm : Form
{
    private readonly Label error = ProjectDialogStyle.Message(string.Empty);
    private readonly ListBox recents = new()
    {
        AccessibleName = "Nedavni projekti",
        Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.None,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        DrawMode = DrawMode.OwnerDrawFixed,
        IntegralHeight = false,
        Margin = Padding.Empty,
    };

    internal ProjectStartForm(bool allowStandaloneEditor = true)
    {
        ProjectDialogStyle.Apply(this);
        Text = "ArcticC IDE · Projekti";
        if (!allowStandaloneEditor)
        {
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
        }
        ClientSize = new Size(704, 470);
        MinimumSize = new Size(600, 410);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 6,
        };
        layout.RowStyles.Add(new(SizeType.Absolute, 65));
        layout.RowStyles.Add(new(SizeType.Absolute, 65));
        layout.RowStyles.Add(new(SizeType.Absolute, 38));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 52));
        layout.RowStyles.Add(new(SizeType.Absolute, 40));

        layout.Controls.Add(ProjectDialogStyle.Heading("Projekti ArcticC"), 0, 0);

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new(SizeType.Percent, 50));
        Button openButton = ProjectDialogStyle.Button("Odpri projekt", icon: IdeIcon.OpenFile);
        openButton.AccessibleDescription = "Izberi datoteko arcticc.json v obstoječem projektu.";
        openButton.Margin = new Padding(0, 0, 6, 8);
        openButton.Click += (_, _) => BrowseProject();
        Button createButton = ProjectDialogStyle.Button("Ustvari projekt", primary: true, icon: IdeIcon.Project);
        createButton.Margin = new Padding(6, 0, 0, 8);
        createButton.Click += (_, _) => CreateProject();
        actions.Controls.Add(openButton, 0, 0);
        actions.Controls.Add(createButton, 1, 0);
        layout.Controls.Add(actions, 0, 1);

        layout.Controls.Add(ProjectDialogStyle.Label("Nedavni projekti"), 0, 2);
        IReadOnlyList<string> projects = RecentProjects.Read();
        if (projects.Count > 0)
        {
            recents.DisplayMember = nameof(RecentProject.Title);
            foreach (string manifest in projects)
                recents.Items.Add(new RecentProject(manifest));
            recents.ItemHeight = LogicalToDeviceUnits(53);
            recents.DrawItem += DrawRecentProject;
            recents.MouseDoubleClick += (_, args) =>
            {
                if (args.Button == MouseButtons.Left && recents.IndexFromPoint(args.Location) >= 0)
                    OpenRecentProject();
            };
            recents.KeyDown += (_, args) =>
            {
                if (args.KeyCode != Keys.Enter)
                    return;
                args.SuppressKeyPress = true;
                OpenRecentProject();
            };
            layout.Controls.Add(recents, 0, 3);
        }
        else
        {
            var hint = ProjectDialogStyle.Label("Z gumbom Odpri projekt izberi datoteko arcticc.json.");
            hint.TextAlign = ContentAlignment.TopLeft;
            hint.Padding = new Padding(14, 14, 14, 0);
            hint.BackColor = ProjectDialogStyle.Surface;
            layout.Controls.Add(hint, 0, 3);
        }

        layout.Controls.Add(error, 0, 4);
        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        Button cancel = ProjectDialogStyle.Button(allowStandaloneEditor ? "Zapri" : "Prekliči", width: 106);
        cancel.Dock = DockStyle.Right;
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(cancel);
        CancelButton = cancel;
        if (allowStandaloneEditor)
        {
            Button standalone = ProjectDialogStyle.Button("Odpri urejevalnik", width: 168, icon: IdeIcon.Xml);
            standalone.Dock = DockStyle.Left;
            standalone.DialogResult = DialogResult.OK;
            footer.Controls.Add(standalone);
        }
        layout.Controls.Add(footer, 0, 5);
        Controls.Add(layout);
        ActiveControl = openButton;
    }

    internal ProjectWorkspace? SelectedProject { get; private set; }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        recents.ItemHeight = LogicalToDeviceUnits(53);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && recents.Parent is null)
            recents.Dispose();
        base.Dispose(disposing);
    }

    private void BrowseProject()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Odpri projekt ArcticC",
            Filter = "Projekt ArcticC (arcticc.json)|arcticc.json",
            InitialDirectory = recents.SelectedItem is RecentProject recent
                ? recent.DirectoryPath : ProjectDialogStyle.DefaultLocation,
            CheckFileExists = true,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            OpenProject(picker.FileName);
    }

    private void OpenRecentProject()
    {
        if (recents.SelectedItem is RecentProject project)
            OpenProject(project.ManifestPath);
    }

    private void OpenProject(string path)
    {
        try
        {
            SelectProject(ProjectWorkspace.Open(path));
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception))
        {
            error.Text = exception.Message;
        }
    }

    private void CreateProject()
    {
        using var dialog = new NewProjectForm();
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Project is { } project)
            SelectProject(project);
    }

    private void SelectProject(ProjectWorkspace project)
    {
        SelectedProject = project;
        DialogResult = DialogResult.OK;
    }

    private void DrawRecentProject(object? sender, DrawItemEventArgs args)
    {
        if (args.Index < 0 || recents.Items[args.Index] is not RecentProject project)
            return;

        bool selected = (args.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(selected ? ProjectDialogStyle.Selection : ProjectDialogStyle.Surface);
        args.Graphics.FillRectangle(background, args.Bounds);
        int inset = LogicalToDeviceUnits(14);
        int width = Math.Max(0, args.Bounds.Width - inset * 2);
        int half = args.Bounds.Height / 2;
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(args.Graphics, project.Name, Font,
            new Rectangle(args.Bounds.Left + inset, args.Bounds.Top + LogicalToDeviceUnits(2), width, half),
            ProjectDialogStyle.Text, flags);
        TextRenderer.DrawText(args.Graphics, project.DirectoryPath, Font,
            new Rectangle(args.Bounds.Left + inset, args.Bounds.Top + half - LogicalToDeviceUnits(1), width, half),
            ProjectDialogStyle.Muted, flags);
        args.DrawFocusRectangle();
    }

    private sealed record RecentProject(string ManifestPath)
    {
        public string DirectoryPath => Path.GetDirectoryName(ManifestPath)!;
        public string Name => Path.GetFileName(DirectoryPath) is { Length: > 0 } name ? name : DirectoryPath;
        public string Title => $"{Name}, {DirectoryPath}";
    }
}

internal sealed class NewProjectForm : Form
{
    private readonly RadioButton consoleTemplate = new() { Text = "Konzolna aplikacija", AutoSize = true, Checked = true };
    private readonly RadioButton emptyTemplate = new() { Text = "Prazen projekt", AutoSize = true };
    private readonly RadioButton visualTemplate = new() { Text = "Vizualna aplikacija", AutoSize = true };
    private readonly RadioButton systemTemplate = new() { Text = "Operacijski sistem", AutoSize = true };
    private readonly TextBox nameInput = ProjectDialogStyle.Input("Ime projekta");
    private readonly TextBox directoryInput = ProjectDialogStyle.Input("Nadrejena mapa");
    private readonly Label error = ProjectDialogStyle.Message(string.Empty);

    internal NewProjectForm()
    {
        ProjectDialogStyle.Apply(this);
        Text = "Ustvari projekt ArcticC";
        ClientSize = new Size(598, 452);
        MinimumSize = new Size(540, 474);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        directoryInput.Text = ProjectDialogStyle.DefaultLocation;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 10,
        };
        layout.RowStyles.Add(new(SizeType.Absolute, 58));
        layout.RowStyles.Add(new(SizeType.Absolute, 26));
        layout.RowStyles.Add(new(SizeType.Absolute, 56));
        layout.RowStyles.Add(new(SizeType.Absolute, 32));
        layout.RowStyles.Add(new(SizeType.Absolute, 26));
        layout.RowStyles.Add(new(SizeType.Absolute, 39));
        layout.RowStyles.Add(new(SizeType.Absolute, 26));
        layout.RowStyles.Add(new(SizeType.Absolute, 39));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 40));
        layout.Controls.Add(ProjectDialogStyle.Heading("Novi projekt"), 0, 0);
        layout.Controls.Add(ProjectDialogStyle.Label("Predloga"), 0, 1);

        var templates = new FlowLayoutPanel
        {
            AccessibleName = "Predloga projekta",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            WrapContents = true,
        };
        consoleTemplate.Margin = new Padding(0, 4, 20, 0);
        emptyTemplate.Margin = new Padding(0, 4, 20, 0);
        visualTemplate.Margin = new Padding(0, 4, 20, 0);
        systemTemplate.Margin = new Padding(0, 4, 0, 0);
        templates.Controls.Add(consoleTemplate);
        templates.Controls.Add(emptyTemplate);
        templates.Controls.Add(visualTemplate);
        templates.Controls.Add(systemTemplate);
        layout.Controls.Add(templates, 0, 2);

        const string consoleDescription = "Ustvari arcticc.json in main.arcticc za zagon s tipko F5.";
        const string emptyDescription = "Ustvari samo arcticc.json.";
        const string visualDescription = "Ustvari postavitev in kodo ArcticC za dogodke v brskalniku.";
        const string systemDescription = "Ustvari zagonski zaslon, namizje in sistemske aplikacije za QEMU.";
        consoleTemplate.AccessibleDescription = consoleDescription;
        emptyTemplate.AccessibleDescription = emptyDescription;
        visualTemplate.AccessibleDescription = visualDescription;
        systemTemplate.AccessibleDescription = systemDescription;
        Label templateDescription = ProjectDialogStyle.Label(consoleDescription);
        consoleTemplate.CheckedChanged += (_, _) => { if (consoleTemplate.Checked) templateDescription.Text = consoleDescription; };
        emptyTemplate.CheckedChanged += (_, _) => { if (emptyTemplate.Checked) templateDescription.Text = emptyDescription; };
        visualTemplate.CheckedChanged += (_, _) => { if (visualTemplate.Checked) templateDescription.Text = visualDescription; };
        systemTemplate.CheckedChanged += (_, _) => { if (systemTemplate.Checked) templateDescription.Text = systemDescription; };
        layout.Controls.Add(templateDescription, 0, 3);
        layout.Controls.Add(ProjectDialogStyle.Label("Ime projekta"), 0, 4);
        layout.Controls.Add(nameInput, 0, 5);
        layout.Controls.Add(ProjectDialogStyle.Label("Nadrejena mapa"), 0, 6);

        var location = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = Padding.Empty,
        };
        location.ColumnStyles.Add(new(SizeType.Percent, 100));
        location.ColumnStyles.Add(new(SizeType.Absolute, 114));
        Button browse = ProjectDialogStyle.Button("Prebrskaj", icon: IdeIcon.OpenFile);
        browse.Margin = new Padding(8, 0, 0, 5);
        browse.Click += (_, _) => BrowseLocation();
        location.Controls.Add(directoryInput, 0, 0);
        location.Controls.Add(browse, 1, 0);
        layout.Controls.Add(location, 0, 7);
        layout.Controls.Add(error, 0, 8);

        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        Button create = ProjectDialogStyle.Button("Ustvari projekt", primary: true, width: 142, icon: IdeIcon.Project);
        create.Dock = DockStyle.Right;
        create.Click += (_, _) => CreateProject();
        Button cancel = ProjectDialogStyle.Button("Prekliči", width: 102);
        cancel.Dock = DockStyle.Left;
        cancel.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(create);
        footer.Controls.Add(cancel);
        layout.Controls.Add(footer, 0, 9);
        Controls.Add(layout);
        AcceptButton = create;
        CancelButton = cancel;
        ActiveControl = nameInput;
    }

    internal ProjectWorkspace? Project { get; private set; }

    private void BrowseLocation()
    {
        using var picker = new FolderBrowserDialog
        {
            Description = "Izberi nadrejeno mapo za novi projekt",
            SelectedPath = Directory.Exists(directoryInput.Text) ? directoryInput.Text : ProjectDialogStyle.DefaultLocation,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            directoryInput.Text = picker.SelectedPath;
    }

    private void CreateProject()
    {
        try
        {
            ProjectTemplate template = systemTemplate.Checked ? ProjectTemplate.FreestandingSystem :
                visualTemplate.Checked ? ProjectTemplate.VisualApplication :
                emptyTemplate.Checked ? ProjectTemplate.Empty : ProjectTemplate.ConsoleApplication;
            Project = ProjectWorkspace.Create(directoryInput.Text, nameInput.Text, template);
            DialogResult = DialogResult.OK;
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception))
        {
            error.Text = exception.Message;
        }
    }
}

internal static class ProjectDialogStyle
{
    internal static readonly Color Canvas = Color.FromArgb(21, 29, 42);
    internal static readonly Color Surface = Color.FromArgb(16, 23, 34);
    internal static readonly Color Text = Color.FromArgb(220, 231, 245);
    internal static readonly Color Muted = Color.FromArgb(164, 184, 209);
    internal static readonly Color Selection = Color.FromArgb(42, 64, 86);
    private static readonly Color Accent = Color.FromArgb(133, 219, 193);
    private static readonly Color AccentText = Color.FromArgb(15, 44, 37);
    private static readonly Color Border = Color.FromArgb(56, 73, 96);
    private static readonly Color Error = Color.FromArgb(255, 171, 177);

    internal static string DefaultLocation
    {
        get
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Directory.Exists(documents) ? documents : Environment.CurrentDirectory;
        }
    }

    internal static void Apply(Form dialog)
    {
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        dialog.StartPosition = FormStartPosition.CenterScreen;
        dialog.BackColor = Canvas;
        dialog.ForeColor = Text;
        SetFont(dialog, 10.5f, FontStyle.Regular);
        dialog.MaximizeBox = false;
        dialog.MinimizeBox = false;
    }

    internal static Label Label(string value) => new()
    {
        Text = value,
        Dock = DockStyle.Fill,
        ForeColor = Muted,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = Padding.Empty,
    };

    internal static Label Heading(string value)
    {
        Label label = Label(value);
        label.ForeColor = Text;
        SetFont(label, 22f, FontStyle.Bold);
        return label;
    }

    internal static Label Message(string value)
    {
        Label label = Label(value);
        label.AccessibleRole = AccessibleRole.Alert;
        label.ForeColor = Error;
        label.AutoEllipsis = true;
        return label;
    }

    internal static Button Button(string value, bool primary = false, int width = 112, IdeIcon? icon = null)
    {
        Button button = icon is IdeIcon glyph ? new IdeIconButton(glyph) : new Button();
        button.Text = value;
        button.Dock = DockStyle.Fill;
        button.Width = width;
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = primary ? AccentText : Text;
        button.BackColor = primary ? Accent : Color.FromArgb(27, 38, 55);
        button.Margin = Padding.Empty;
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(167, 234, 213) : Selection;
        return button;
    }

    internal static TextBox Input(string name) => new()
    {
        AccessibleName = name,
        Dock = DockStyle.Top,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Surface,
        ForeColor = Text,
        Margin = Padding.Empty,
    };

    internal static bool IsProjectError(Exception exception) => exception is ProjectManifestException or IOException
        or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    private static void SetFont(Control control, float size, FontStyle style)
    {
        var font = new Font("Segoe UI", size, style);
        control.Font = font;
        control.Disposed += (_, _) => font.Dispose();
    }
}
