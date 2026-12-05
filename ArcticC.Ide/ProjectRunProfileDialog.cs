using System.Text.Json;
using ArcticC.Compiler;

namespace ArcticC.Ide;

internal sealed class ProjectRunProfileDialog : Form
{
    private readonly TextBox name = ProjectDialogStyle.Input("Ime profila");
    private readonly TextBox entry = ProjectDialogStyle.Input("Zagonska datoteka profila");
    private readonly TextBox workingDirectory = ProjectDialogStyle.Input("Delovna mapa profila");
    private readonly TextBox arguments = ProjectDialogStyle.Input("Argumenti profila");
    private readonly ComboBox target = Choice("Način zagona profila");
    private readonly ComboBox configuration = Choice("Konfiguracija profila");
    private readonly ComboBox architecture = Choice("Platforma profila");
    private readonly Label error = ProjectDialogStyle.Message(string.Empty);
    private sealed record LaunchChoice(ProjectRunTarget Target)
    {
        public override string ToString() => ProjectRunProfile.TargetLabel(Target);
    }

    internal ProjectRunProfile? Profile { get; private set; }

    internal ProjectRunProfileDialog(string root, ProjectRunProfile? previous, IReadOnlyList<ProjectRunProfile> profiles,
        IReadOnlyList<ProjectRunTarget> targets)
    {
        ProjectDialogStyle.Apply(this);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = previous is null ? "Nov profil zagona" : "Uredi profil zagona";
        ClientSize = new Size(540, 542);
        MinimumSize = new Size(445, 530);

        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1 };
        fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        AddField(name, "Ime", "Npr. Preizkus z vzorčnimi podatki", previous?.Name, 64);
        target.Items.AddRange(targets.Select(value => new LaunchChoice(value)).ToArray());
        target.SelectedIndex = Math.Max(0, targets.ToList().IndexOf(previous?.Target ?? targets[0]));
        AddChoice(target, "Način");
        configuration.Items.AddRange(["Kot v projektu", "Debug", "Release"]);
        configuration.SelectedIndex = previous?.DebugBuild is bool debug ? debug ? 1 : 2 : 0;
        AddChoice(configuration, "Konfiguracija gradnje");
        architecture.Items.AddRange(["Kot v projektu", "Any CPU", "x86", "x64"]);
        architecture.SelectedIndex = previous?.Architecture switch
        {
            NativeArchitecture.AnyCpu => 1, NativeArchitecture.X86 => 2, NativeArchitecture.X64 => 3, _ => 0,
        };
        AddChoice(architecture, "Platforma gradnje");
        Label entryLabel = AddField(entry, "Zagonska datoteka (neobvezno)", "main.arcticc ali src\\main.arcticc", previous?.Entry, 4096);
        AddField(workingDirectory, "Delovna mapa (neobvezno)", "Privzeto koren projekta", previous?.WorkingDirectory, 4096);
        AddField(arguments, "Argumenti (JSON seznam)", "[\"Ana Novak\", \"--izpis\"]", previous is null ? null : JsonSerializer.Serialize(previous.Arguments), 64 * 1024);
        arguments.Multiline = true;
        arguments.AcceptsReturn = true;
        arguments.ScrollBars = ScrollBars.Vertical;
        arguments.Dock = DockStyle.Fill;
        fields.RowStyles[^1].SizeType = SizeType.Percent;
        fields.RowStyles[^1].Height = 100;
        error.AutoEllipsis = false;
        AddRow(error, SizeType.Absolute, 46);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button save = ProjectDialogStyle.Button("Shrani profil", primary: true, width: 137, icon: IdeIcon.Save);
        Button cancel = ProjectDialogStyle.Button("Prekliči", width: 103, icon: IdeIcon.Close);
        save.Dock = cancel.Dock = DockStyle.None;
        save.Height = cancel.Height = 32;
        save.Margin = new Padding(8, 0, 0, 0);
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.Add(save);
        actions.Controls.Add(cancel);
        AddRow(actions, SizeType.Absolute, 36);
        Controls.Add(fields);
        AcceptButton = save;
        CancelButton = cancel;
        Shown += (_, _) => name.Focus();
        target.SelectedIndexChanged += (_, _) => UpdateFields();
        UpdateFields();
        save.Click += (_, _) =>
        {
            ProjectRunProfile? profile = ReadFields(root, previous, profiles);
            if (profile is null)
                return;
            Profile = profile;
            DialogResult = DialogResult.OK;
        };

        void UpdateFields()
        {
            if (target.SelectedItem is not LaunchChoice choice)
                return;
            ProjectRunTarget mode = choice.Target;
            entry.Enabled = mode is ProjectRunTarget.Interpreter or ProjectRunTarget.NativeDebug or ProjectRunTarget.NativeBuild or ProjectRunTarget.Tests;
            entryLabel.Text = mode == ProjectRunTarget.Tests ? "Test ali mapa testov (neobvezno)" : "Zagonska datoteka (neobvezno)";
            entry.PlaceholderText = mode == ProjectRunTarget.Tests ? "tests ali tests\\ime.test.arcticc" : "main.arcticc ali src\\main.arcticc";
            workingDirectory.Enabled = arguments.Enabled = mode is ProjectRunTarget.Interpreter or ProjectRunTarget.NativeDebug;
            architecture.Enabled = mode is ProjectRunTarget.NativeBuild or ProjectRunTarget.NativeDebug;
            configuration.Enabled = mode == ProjectRunTarget.NativeBuild;
        }

        Label AddField(TextBox input, string label, string placeholder, string? value, int maximumLength)
        {
            input.PlaceholderText = placeholder;
            input.Text = value ?? string.Empty;
            input.MaxLength = maximumLength;
            Label caption = ProjectDialogStyle.Label(label);
            AddRow(caption, SizeType.Absolute, 26);
            AddRow(input, SizeType.Absolute, 30);
            return caption;
        }

        void AddChoice(ComboBox input, string label)
        {
            AddRow(ProjectDialogStyle.Label(label), SizeType.Absolute, 26);
            AddRow(input, SizeType.Absolute, 30);
        }

        void AddRow(Control child, SizeType sizeType, float height)
        {
            int row = fields.RowCount++;
            fields.RowStyles.Add(new(sizeType, height));
            fields.Controls.Add(child, 0, row);
        }
    }

    private ProjectRunProfile? ReadFields(string root, ProjectRunProfile? previous, IReadOnlyList<ProjectRunProfile> profiles)
    {
        if (target.SelectedItem is not LaunchChoice selected)
            return Invalid("Izberi način zagona.");
        string[] values;
        try
        {
            values = !arguments.Enabled || string.IsNullOrWhiteSpace(arguments.Text) ? [] :
                JsonSerializer.Deserialize<string[]>(arguments.Text) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            return Invalid("Argumente vnesi kot JSON seznam nizov.", arguments);
        }

        NativeArchitecture? platform = architecture.Enabled ? architecture.SelectedIndex switch
        {
            1 => NativeArchitecture.AnyCpu, 2 => NativeArchitecture.X86, 3 => NativeArchitecture.X64, _ => null,
        } : null;
        bool? debug = configuration.Enabled ? configuration.SelectedIndex switch { 1 => true, 2 => false, _ => null } : null;
        var profile = new ProjectRunProfile(name.Text.Trim(), entry.Enabled ? OptionalText(entry) : null,
            workingDirectory.Enabled ? OptionalText(workingDirectory) : null, values, selected.Target, platform, debug);
        if (!profile.HasValidName || profiles.Any(item => item != previous && ProjectRunProfiles.NameMatches(item.Name, profile.Name)))
            return Invalid("Vnesi enolično ime profila.", name);
        if (!profile.HasValidArguments)
            return Invalid("Argumenti so predolgi ali vsebujejo neveljavno vrednost.", arguments);
        if (!profile.TryResolve(root, out _, out string directory))
            return Invalid(profile.Target == ProjectRunTarget.Tests ? "Vnesi relativno pot do testa ali mape znotraj projekta." :
                "Vnesi relativni poti znotraj projekta. Zagonska datoteka mora imeti končnico .arcticc.");
        if (!Directory.Exists(directory))
            return Invalid("Izbrana delovna mapa ne obstaja.", workingDirectory);
        return profile;

        ProjectRunProfile? Invalid(string message, TextBox? field = null)
        {
            error.Text = message;
            field?.Focus();
            return null;
        }
    }

    private static string? OptionalText(TextBox field) => field.Text.Trim() is { Length: > 0 } value ? value : null;

    private static ComboBox Choice(string name) => new()
    {
        AccessibleName = name, Dock = DockStyle.Top, Margin = Padding.Empty,
        BackColor = ProjectDialogStyle.Surface, ForeColor = ProjectDialogStyle.Text,
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
    };
}
