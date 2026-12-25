using ArcticC.Compiler;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private enum BuildProfile { Release, Debug }
    private sealed record BuildPlatform(NativeArchitecture Architecture, string Label);

    private readonly ComboBox buildConfiguration = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = PanelColor,
        ForeColor = TextColor,
        Width = 80,
        Margin = new Padding(0, 7, 8, 0),
        AccessibleName = "Konfiguracija gradnje",
    };

    private readonly ComboBox buildPlatform = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = PanelColor,
        ForeColor = TextColor,
        Width = 80,
        Margin = new Padding(0, 7, 8, 0),
        AccessibleName = "Platforma gradnje",
        DisplayMember = nameof(BuildPlatform.Label),
    };

    private readonly IdeIconButton buildButton = MakeCommandButton(IdeIcon.Build);
    private readonly CheckBox incrementalBuild = new()
    {
        Text = "Inkrementalno", AutoSize = true, ForeColor = TextColor, Margin = new Padding(6, 8, 2, 0)
    };
    private readonly Label buildConfigurationLabel = MakeLabel("Konfiguracija");
    private readonly Label buildPlatformLabel = MakeLabel("Platforma");
    private readonly Label systemBuildPlatform = MakeLabel("x86 · Multiboot");
    private string? buildPreferencesProjectRoot;
    private ProjectBuildPreferences standaloneBuildPreferences;
    private bool restoringBuildPreferences;

    private bool IsDebugBuildSelected => buildConfiguration.SelectedItem is BuildProfile.Debug;
    private BuildPlatform SelectedBuildPlatform => (BuildPlatform)buildPlatform.SelectedItem!;
    private BuildPlatform ResolveBuildPlatform(NativeArchitecture? architecture) => architecture is { } target
        ? buildPlatform.Items.Cast<BuildPlatform>().First(platform => platform.Architecture == target) : SelectedBuildPlatform;

    private Control CreateBuildToolbar()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            WrapContents = false,
        };
        buildConfigurationLabel.Dock = DockStyle.None;
        buildConfigurationLabel.AutoSize = true;
        buildConfigurationLabel.Margin = new Padding(2, 10, 12, 0);
        toolbar.Controls.Add(buildConfigurationLabel);
        buildConfiguration.Items.AddRange([BuildProfile.Release, BuildProfile.Debug]);
        buildConfiguration.SelectedItem = BuildProfile.Release;
        shortcuts.SetToolTip(buildConfiguration, "Release uporabi optimizacije. Debug doda razhroščevalne simbole.");
        toolbar.Controls.Add(buildConfiguration);

        buildPlatformLabel.Dock = DockStyle.None;
        buildPlatformLabel.AutoSize = true;
        buildPlatformLabel.Margin = new Padding(2, 10, 6, 0);
        toolbar.Controls.Add(buildPlatformLabel);
        buildPlatform.Items.AddRange([
            new BuildPlatform(NativeArchitecture.AnyCpu, "Any CPU"),
            new BuildPlatform(NativeArchitecture.X86, "x86"),
            new BuildPlatform(NativeArchitecture.X64, "x64"),
        ]);
        buildPlatform.SelectedIndex = 0;
        buildConfiguration.SelectedIndexChanged += (_, _) => SaveProjectBuildPreferences();
        buildPlatform.SelectedIndexChanged += (_, _) => SaveProjectBuildPreferences();
        shortcuts.SetToolTip(buildPlatform, "Any CPU uporabi privzeti cilj GCC. x86 zgradi 32-bitni, x64 pa 64-bitni program.");
        toolbar.Controls.Add(buildPlatform);

        systemBuildPlatform.Dock = DockStyle.None;
        systemBuildPlatform.AutoSize = true;
        systemBuildPlatform.Margin = new Padding(2, 10, 12, 0);
        systemBuildPlatform.Visible = false;
        toolbar.Controls.Add(systemBuildPlatform);

        buildButton.Margin = new Padding(0, 2, 0, 0);
        AddToolbarButton(toolbar, buildButton, "Prevedi .exe", "Prevedi v samostojni .exe (Ctrl+Shift+B)", () => _ = BuildWorkspaceAsync());
        shortcuts.SetToolTip(incrementalBuild, "Pri gradnji za računalnik ponovno uporabi nespremenjene prevedene module.");
        toolbar.Controls.Add(incrementalBuild);
        bootImageInspectorButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, bootImageInspectorButton, BootImageInspectorName, BootImageInspectorHint, ShowBootImageInspector);
        arcticFsBrowserButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, arcticFsBrowserButton, ArcticFsBrowserName, ArcticFsBrowserHint, ShowArcticFsBrowser);
        kernelDiagnosticsButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, kernelDiagnosticsButton, KernelDiagnosticsName, KernelDiagnosticsHint, ShowKernelDiagnostics);
        osScenarioButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, osScenarioButton, OsScenarioCommand, OsScenarioHint, () => _ = RunOsScenarioTestsAsync());
        runProfilesButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, runProfilesButton, "Profili zagona", "Izberi ali uredi profil zagona", ShowRunProfiles);
        applicationPackageButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, applicationPackageButton, "Paket aplikacije", "Ustvari ali namesti paket aplikacije ArcticC", ShowApplicationPackageMenu);
        explorerButton.Margin = new Padding(9, 2, 0, 0);
        AddToolbarButton(toolbar, explorerButton, "Raziskovalec", "Pokaži ali skrij raziskovalec (Ctrl+Shift+E)", ToggleExplorer);
        projectButton.Margin = new Padding(6, 2, 0, 0);
        AddToolbarButton(toolbar, projectButton, "Projekt", "Odpri ali ustvari projekt", SelectProject);
        return toolbar;
    }

    internal void RestoreProjectBuildPreferences(string? rootPath)
    {
        if (string.Equals(rootPath, buildPreferencesProjectRoot, StringComparison.OrdinalIgnoreCase))
            return;

        buildPreferencesProjectRoot = rootPath;
        ProjectBuildPreferences settings = rootPath is null ? standaloneBuildPreferences : ProjectBuildPreferences.Read(rootPath);
        restoringBuildPreferences = true;
        try
        {
            buildConfiguration.SelectedItem = settings.Debug ? BuildProfile.Debug : BuildProfile.Release;
            buildPlatform.SelectedItem = buildPlatform.Items.Cast<BuildPlatform>()
                .First(item => item.Architecture == settings.Architecture);
        }
        finally
        {
            restoringBuildPreferences = false;
        }
    }

    private void SaveProjectBuildPreferences()
    {
        if (restoringBuildPreferences ||
            buildPlatform.SelectedItem is not BuildPlatform platform || buildConfiguration.SelectedItem is not BuildProfile profile)
            return;

        var settings = new ProjectBuildPreferences(platform.Architecture, profile == BuildProfile.Debug);
        if (buildPreferencesProjectRoot is not { } rootPath)
            standaloneBuildPreferences = settings;
        else if (!settings.TrySave(rootPath))
            status.Text = "Nastavitev gradnje ni bilo mogoče shraniti.";
    }

    private void UpdateBuildControls()
    {
        bool available = CanStartProgram;
        buildButton.Icon = workspaceIsFreestanding ? IdeIcon.SystemImage : IdeIcon.Build;
        if (workspaceIsFreestanding)
            SetCommandHint(buildButton, "Zgradi sliko OS", "Zgradi zagonsko sliko OS (Ctrl+Shift+B)");
        else
            SetCommandHint(buildButton, "Prevedi .exe", "Prevedi v samostojni .exe (Ctrl+Shift+B)");
        buildButton.Enabled = available && CanRunProject;
        incrementalBuild.Visible = !workspaceIsFreestanding;
        incrementalBuild.Enabled = available;
        SetCommandVisible(bootImageInspectorButton, workspaceIsFreestanding);
        bootImageInspectorButton.Enabled = !IsDocumentLocked;
        SetCommandVisible(arcticFsBrowserButton, workspaceIsFreestanding);
        arcticFsBrowserButton.Enabled = !IsDocumentLocked;
        SetCommandVisible(kernelDiagnosticsButton, workspaceIsFreestanding);
        kernelDiagnosticsButton.Enabled = !IsDocumentLocked;
        SetCommandVisible(osScenarioButton, workspaceIsFreestanding);
        osScenarioButton.Enabled = available && workspaceIsFreestanding;
        buildConfigurationLabel.Visible = buildConfiguration.Visible = !workspaceIsFreestanding;
        buildPlatformLabel.Visible = buildPlatform.Visible = !workspaceIsFreestanding;
        systemBuildPlatform.Visible = workspaceIsFreestanding;
        SetCommandVisible(applicationPackageButton, workspaceIsFreestanding);
        applicationPackageButton.Enabled = CanBuildApplicationPackage || IsOsPreviewRunning;
        buildConfiguration.Enabled = available;
        buildPlatform.Enabled = available;
        projectButton.Enabled = CanChangeWorkspace;
        explorer.EntryActionsEnabled = !IsDocumentLocked;
        UpdateRunProfileControls();
    }
}
