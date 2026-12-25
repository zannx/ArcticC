namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly IdeIconButton runProfilesButton = MakeCommandButton(IdeIcon.RunFile);
    private ProjectRunProfiles runProfiles = ProjectRunProfiles.Empty;

    private bool SupportsRunProfiles => workspaceProjectRoot is not null;

    private IReadOnlyList<ProjectRunTarget> AvailableRunProfileTargets() => workspaceIsFreestanding
        ? VisualProjectRoot is not null ? [ProjectRunTarget.Qemu, ProjectRunTarget.KernelDebug, ProjectRunTarget.SystemBrowser, ProjectRunTarget.Tests] :
            [ProjectRunTarget.Qemu, ProjectRunTarget.KernelDebug, ProjectRunTarget.Tests]
        : VisualProjectRoot is not null ? [ProjectRunTarget.HostedBrowser, ProjectRunTarget.Interpreter, ProjectRunTarget.NativeDebug,
            ProjectRunTarget.NativeBuild, ProjectRunTarget.Tests] :
            [ProjectRunTarget.Interpreter, ProjectRunTarget.NativeDebug, ProjectRunTarget.NativeBuild, ProjectRunTarget.Tests];

    private void RestoreRunProfiles(string? root)
    {
        runProfiles = root is null ? ProjectRunProfiles.Empty : ProjectRunProfiles.Read(root);
    }

    private void UpdateRunProfileControls()
    {
        bool supported = SupportsRunProfiles;
        SetCommandVisible(runProfilesButton, supported);
        runProfilesButton.Enabled = supported && CanStartProgram;
        string name = runProfiles.Active?.Name ?? "Privzeti zagon";
        SetCommandHint(runProfilesButton, "Profili zagona", $"Izberi ali uredi profil zagona · {name}");
    }

    private void ShowRunProfiles()
    {
        if (!CanStartProgram || !SupportsRunProfiles || workspaceProjectRoot is not { } root)
            return;

        runProfiles = ProjectRunProfiles.Read(root);
        UpdateRunProfileControls();
        IReadOnlyList<ProjectRunTarget> targets = AvailableRunProfileTargets();
        var items = new List<IdeQuickItem>
        {
            new("Privzeti zagon", "Zagonska datoteka projekta in delovna mapa projekta", IdeIcon.Run,
                () => SelectRunProfile(root, null)),
        };
        foreach (ProjectRunProfile profile in runProfiles.Profiles)
        {
            string entry = ProjectRunProfile.TargetLabel(profile.Target);
            if (profile.Entry is { } path)
                entry += $" · {path}";
            if (ProjectRunProfiles.NameMatches(profile.Name, runProfiles.Selected))
                entry = $"Izbrano · {entry}";
            items.Add(new(profile.Name, entry, IdeIcon.RunFile, () => SelectRunProfile(root, profile.Name),
                Enabled: targets.Contains(profile.Target)));
        }
        items.Add(new("Nov profil zagona", "Nastavi datoteko, argumente in delovno mapo", IdeIcon.NewFile,
            () => EditRunProfile(root, null), Enabled: runProfiles.Profiles.Length < ProjectRunProfiles.MaximumProfiles));
        if (runProfiles.Active is { } active)
        {
            items.Add(new("Uredi izbrani profil", active.Name, IdeIcon.Rename, () => EditRunProfile(root, active)));
            items.Add(new("Odstrani izbrani profil", active.Name, IdeIcon.Trash, () => RemoveRunProfile(root, active)));
        }

        using var picker = new IdeQuickPicker("Profili zagona", "Poišči profil ali ukaz", items);
        if (picker.ShowDialog(this) == DialogResult.OK && picker.SelectedItem is { Enabled: true } item)
            item.Execute();
    }

    private void SelectRunProfile(string root, string? name) => SaveRunProfiles(root, runProfiles with { Selected = name });

    private void EditRunProfile(string root, ProjectRunProfile? previous)
    {
        using var dialog = new ProjectRunProfileDialog(root, previous, runProfiles.Profiles, AvailableRunProfileTargets());
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Profile is not { } updated)
            return;

        ProjectRunProfile[] profiles = previous is null ? [..runProfiles.Profiles, updated] :
            runProfiles.Profiles.Select(profile => profile == previous ? updated : profile).ToArray();
        SaveRunProfiles(root, new(updated.Name, profiles));
    }

    private void RemoveRunProfile(string root, ProjectRunProfile profile)
    {
        if (MessageBox.Show(this, $"Odstranim profil »{profile.Name}«?", "Profili zagona", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            SaveRunProfiles(root, new(null, runProfiles.Profiles.Where(item => item != profile).ToArray()));
    }

    private void SaveRunProfiles(string root, ProjectRunProfiles settings)
    {
        if (!settings.TrySave(root))
        {
            MessageBox.Show(this, "Profilov zagona ni bilo mogoče shraniti.", "Profili zagona", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        runProfiles = settings;
        UpdateRunProfileControls();
        UpdateDebugControls();
        status.Text = $"Profil zagona · {runProfiles.Active?.Name ?? "Privzeti zagon"}";
    }
}
