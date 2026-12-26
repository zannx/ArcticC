using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly ProjectExplorer explorer = new(Canvas, PanelColor, TextColor, MutedText, Border)
    {
        Dock = DockStyle.Fill,
    };
    private readonly SplitContainer explorerWorkspace = new()
    {
        Dock = DockStyle.Fill,
        Orientation = Orientation.Vertical,
        FixedPanel = FixedPanel.Panel1,
        SplitterWidth = 6,
        BackColor = Canvas,
    };
    private readonly IdeIconButton explorerButton = MakeCommandButton(IdeIcon.Explorer);
    private readonly IdeIconButton projectButton = MakeCommandButton(IdeIcon.Project);
    private bool explicitExplorerRoot;
    private bool pendingWorkspaceInference;
    private string? workspaceProjectRoot;
    private bool workspaceIsFreestanding;
    private bool closeAfterExplorerTransfer;
    private string? OsApplicationProjectRoot => workspaceIsFreestanding && workspaceProjectRoot is { } root &&
        ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.DesktopLayoutFileName) is not null ? root : null;

    private Control CreateExplorerWorkspace(Control content)
    {
        explorer.FolderRequested += SelectExplorerFolder;
        explorer.OsApplicationRequested += CreateOsApplication;
        explorer.PublishProjectRequested += ShowGitHubPublish;
        explorer.PublishProjectAvailable = () => CanPublishProject &&
            string.Equals(explorer.RootPath, workspaceProjectRoot, StringComparison.OrdinalIgnoreCase);
        explorer.OsApplicationCreationAvailable = () => OsApplicationProjectRoot is not null;
        explorer.FileActivated += OpenExplorerFile;
        explorer.EntryMoved += MoveExplorerDocuments;
        explorer.EntryDeleteRequested += DeleteExplorerEntry;
        explorer.TransferStateChanged += OnExplorerTransferStateChanged;
        explorerWorkspace.Panel1.Controls.Add(explorer);
        explorerWorkspace.Panel2.Controls.Add(content);
        return explorerWorkspace;
    }

    private void InitializeExplorerWidth()
    {
        int explorerMinimum = LogicalToDeviceUnits(156);
        int editorMinimum = LogicalToDeviceUnits(420);
        int available = explorerWorkspace.ClientSize.Width - explorerWorkspace.SplitterWidth;
        if (available < explorerMinimum + editorMinimum)
            return;

        explorerWorkspace.SplitterDistance =
            Math.Clamp(LogicalToDeviceUnits(224), explorerMinimum, available - editorMinimum);
        explorerWorkspace.Panel1MinSize = explorerMinimum;
        explorerWorkspace.Panel2MinSize = editorMinimum;
    }

    private void ToggleExplorer()
    {
        bool wasHidden = explorerWorkspace.Panel1Collapsed;
        explorerWorkspace.Panel1Collapsed = !wasHidden;
        if (wasHidden)
            explorer.Focus();
        else
            activeDocument.FocusContents();
    }

    private void SelectExplorerFolder()
    {
        if (!CanChangeWorkspace)
            return;

        using var dialog = new FolderBrowserDialog
        {
            Description = "Odpri mapo projekta",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = explorer.RootPath ??
                (documentPath is null ? string.Empty : Path.GetDirectoryName(documentPath)!),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || !CanChangeWorkspace)
            return;

        string folder = dialog.SelectedPath;
        try
        {
            if (FindProjectRoot(folder) is { } projectRoot)
                ApplyProject(ProjectWorkspace.Open(projectRoot), folder);
            else
                SetExplorerRoot(folder, project: null);
        }
        catch (ProjectManifestException exception)
        {
            ShowFileError("Projekta ni bilo mogoče odpreti.", exception);
        }
    }

    private void SelectProject()
    {
        if (!CanChangeWorkspace)
            return;

        using var start = new ProjectStartForm(allowStandaloneEditor: false);
        if (start.ShowDialog(this) == DialogResult.OK && start.SelectedProject is { } project)
            ApplyProject(project);
    }

    private bool CanPublishProject => CanChangeWorkspace && workspaceProjectRoot is not null;

    private void ShowGitHubPublish()
    {
        if (!CanPublishProject || workspaceProjectRoot is not { } root)
            return;

        foreach (EditorDocument document in OpenDocuments.ToArray())
        {
            if (document.FilePath is not { } path || !ProjectEntries.ContainsPath(root, path, isFolder: true))
                continue;
            if (!CommitVisualProperties(document))
                return;
            if (document.IsDirty)
            {
                MessageBox.Show(this, "Pred objavo shrani spremembe v projektu (Ctrl+Shift+S).",
                    "Objava na GitHubu", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }

        using var dialog = new GitHubPublishDialog(root, Tooling.GitHubPublisher.Invoke);
        dialog.ShowDialog(this);
        if (dialog.PublishedUrl is { } url)
        {
            status.Text = "Projekt je objavljen na GitHubu";
            QueueOutput(OutputChannel.Build, $"GitHub · {url}{Environment.NewLine}");
        }
    }

    private void ApplyProject(ProjectWorkspace project, string? explorerDirectory = null)
    {
        if (!CanChangeWorkspace)
            return;

        string? source = project.StartupSourcePath;
        EditorDocument? opened = source is null ? null : FindOpenDocument(source);
        DiskDocumentContents? contents = null;
        if (source is not null && opened is null)
        {
            try { contents = ReadDiskDocument(source); }
            catch (Exception exception) when (IsFileError(exception))
            {
                ShowFileError("Začetne datoteke projekta ni bilo mogoče odpreti.", exception);
                return;
            }
        }

        explorerWorkspace.Panel1Collapsed = false;
        SetExplorerRoot(explorerDirectory ?? project.RootPath, project);
        if (explorerDirectory is null)
        {
            if (opened is not null)
                SelectDocumentTab(opened);
            else if (contents is not null)
            {
                EditorDocument? starter = documentTabs.TabPages.Count == 1 &&
                    activeDocument is { IsInitial: true, IsDirty: false, FilePath: null } ? activeDocument : null;
                AddDocument(contents.Source, source, diskBaseline: contents.Stamp);
                if (starter is not null)
                    RemoveDocument(starter);
            }
            else if (documentPath is { } currentPath && !ProjectEntries.ContainsPath(project.RootPath, currentPath, isFolder: true))
                NewDocument();
        }

        RecentProjects.Remember(project.ManifestPath);
        status.Text = $"Projekt · {project.Name}";
    }

    private void SetExplorerRoot(string path, ProjectWorkspace? project)
    {
        string? previousFolder = explorer.RootPath;
        explorer.SetRoot(path);
        explicitExplorerRoot = true;
        pendingWorkspaceInference = false;
        if (workspaceProjectRoot is null && project is null &&
            !string.Equals(previousFolder, explorer.RootPath, StringComparison.OrdinalIgnoreCase))
        {
            ResetWorkspaceActivity();
            SetRunControls();
        }
        SetWorkspaceProjectRoot(project?.RootPath, project?.IsFreestanding == true);
        explorer.SelectDocument(documentPath);
    }

    private void OpenExplorerFile(string path)
    {
        if (IsDocumentLocked || !OpenPath(path))
            explorer.SelectDocument(documentPath);
    }

    private void CreateOsApplication()
    {
        if (IsDocumentLocked || OsApplicationProjectRoot is not { } root)
            return;

        using var dialog = new NewOsApplicationForm();
        if (dialog.ShowDialog(this) != DialogResult.OK || IsDocumentLocked ||
            !string.Equals(root, OsApplicationProjectRoot, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            EditorDocument[] edited = FreestandingApplicationTemplate.GetEditableFiles(root)
                .Select(FindOpenDocument).OfType<EditorDocument>().Distinct().ToArray();
            if (!edited.All(document => CommitVisualProperties(document)) ||
                !edited.All(document => !document.IsDirty || SaveDocument(document)))
                return;

            FreestandingApplicationFiles application = FreestandingApplicationTemplate.Create(root, dialog.ApplicationTitle);
            foreach (string path in application.UpdatedProjectPaths)
                if (FindOpenDocument(path) is { } document)
                    ReloadDocumentFromDisk(document, path);

            if (explorer.RootPath is not { } explorerRoot ||
                !ProjectEntries.ContainsPath(explorerRoot, application.LayoutPath, isFolder: true))
                explorer.SetRoot(root);
            bool opened = OpenPath(application.LayoutPath);
            explorer.RefreshAndReveal(application.LayoutPath);
            if (opened)
                status.Text = $"OS aplikacija ustvarjena · {dialog.ApplicationTitle}";
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception) ||
            exception is VisualMarkupException or LanguageException or NativeCompilationException)
        {
            ShowFileError("OS aplikacije ni bilo mogoče ustvariti.", exception);
        }
    }

    private void MoveExplorerDocuments(string oldPath, string newPath, bool isFolder)
    {
        string? previousDocumentPath = documentPath;
        foreach (EditorDocument document in FindExplorerDocuments(oldPath, isFolder))
        {
            string destination = isFolder
                ? Path.GetFullPath(Path.GetRelativePath(oldPath, document.FilePath!), newPath)
                : newPath;
            if (FindOpenDocument(destination) is { } stale && stale != document)
                DetachExplorerDocument(stale);

            document.FilePath = destination;
            UpdateDocumentLabel(document);
            if (document.IsDirty)
                TrackRecoveryChange(document);
        }

        if (!string.Equals(previousDocumentPath, documentPath, StringComparison.Ordinal))
            UpdateExplorerDocumentPath();
        UpdateBrowserPreviewControl();
    }

    private bool DeleteExplorerEntry(string path, bool isFolder)
    {
        if (IsDocumentLocked)
            return false;

        EditorDocument[] documents = FindExplorerDocuments(path, isFolder);
        string subject = isFolder ? "mapo z vso vsebino" : "datoteko";
        string changes = documents.Any(document => document.IsDirty)
            ? "\n\nZavihki z neshranjenimi spremembami bodo ostali odprti kot neshranjene kopije."
            : string.Empty;
        if (MessageBox.Show(this, $"Premaknem {subject} v koš?\n\n{path}{changes}",
                "Izbriši", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return false;

        try
        {
            ExplorerRecycleBin.Move(path, isFolder);
        }
        catch (Exception exception) when (IsFileError(exception) || exception is OperationCanceledException)
        {
            ShowFileError("Premik v koš ni uspel.", exception);
            return false;
        }

        UpdateDeletedExplorerDocuments(documents);
        UpdateBrowserPreviewControl();
        return true;
    }

    private void UpdateDeletedExplorerDocuments(EditorDocument[] documents)
    {
        EditorDocument[] cleanDocuments = documents.Where(document => !document.IsDirty).ToArray();
        bool activeDetached = activeDocument.IsDirty && documents.Contains(activeDocument);
        foreach (EditorDocument document in documents.Where(document => document.IsDirty))
            DetachExplorerDocument(document);

        if (cleanDocuments.Contains(activeDocument))
        {
            EditorDocument? next = OpenDocuments.FirstOrDefault(document => !cleanDocuments.Contains(document));
            if (next is null)
                AddDocument(string.Empty, path: null, initial: true);
            else
                SelectDocumentTab(next);
        }
        foreach (EditorDocument document in cleanDocuments)
            RemoveDocument(document);

        if (activeDetached)
            UpdateExplorerDocumentPath();
    }

    private EditorDocument[] FindExplorerDocuments(string path, bool isFolder) => OpenDocuments
        .Where(document => document.FilePath is { } source && ProjectEntries.ContainsPath(path, source, isFolder))
        .ToArray();

    private void DetachExplorerDocument(EditorDocument document)
    {
        document.DetachFromFile();
        documentDiskBaselines.Remove(document);
        UpdateDocumentLabel(document);
        TrackRecoveryChange(document);
    }

    private void UpdateExplorerDocumentPath()
    {
        HideModuleHints();
        ScheduleDiagnostics();
        RefreshVisualDesigner(activeDocument);
        explorer.SelectDocument(documentPath);
    }

    private void OnExplorerTransferStateChanged()
    {
        SetRunControls();
        if (closeAfterExplorerTransfer && !explorer.IsTransferring)
        {
            closeAfterExplorerTransfer = false;
            BeginInvoke(Close);
        }
    }

    private void UpdateExplorerWorkspaceControls()
    {
        bool available = CanChangeWorkspace;
        explorer.FolderSelectionEnabled = available;
        if (!available || !pendingWorkspaceInference)
            return;

        pendingWorkspaceInference = false;
        SyncExplorer(documentPath, updateRunControls: false);
    }

    private void SyncExplorer(string? path, bool updateRunControls = true)
    {
        if (!CanChangeWorkspace)
        {
            // Editing another tab is allowed while a program runs. Keep its run context
            // until the operation has completed, then infer from the currently active tab.
            pendingWorkspaceInference = true;
        }
        else if (path is not null && !explicitExplorerRoot)
        {
            string directory = Path.GetDirectoryName(path)!;
            string? projectRoot = FindProjectRoot(directory);
            string? previousFolder = explorer.RootPath;
            if (projectRoot is not null || workspaceProjectRoot is not null || explorer.RootPath is not { } currentRoot ||
                !ProjectEntries.ContainsPath(currentRoot, path, isFolder: true))
                explorer.SetRoot(projectRoot ?? directory);
            if (workspaceProjectRoot is null && projectRoot is null &&
                !string.Equals(previousFolder, explorer.RootPath, StringComparison.OrdinalIgnoreCase))
                ResetWorkspaceActivity();
            SetWorkspaceProjectRoot(projectRoot, ReadFreestandingTarget(projectRoot), updateRunControls);
        }
        else if (workspaceProjectRoot is { } root)
            SetWorkspaceProjectRoot(root, ReadFreestandingTarget(root), updateRunControls);

        explorer.SelectDocument(path);
    }

    private void SetWorkspaceProjectRoot(string? projectRoot, bool freestanding, bool updateRunControls = true)
    {
        if (string.Equals(workspaceProjectRoot, projectRoot, StringComparison.OrdinalIgnoreCase) && workspaceIsFreestanding == freestanding)
            return;

        workspaceProjectRoot = projectRoot;
        workspaceIsFreestanding = freestanding;
        ResetWorkspaceActivity();
        RestoreProjectBuildPreferences(projectRoot);
        RestoreRunProfiles(projectRoot);
        ScheduleDiagnostics();
        if (updateRunControls)
            SetRunControls();
    }

    private static string? FindDocumentProjectRoot(EditorDocument document) => FindDocumentProjectRoot(document.FilePath);

    private static string? FindDocumentProjectRoot(string? path) =>
        path is null ? null : FindProjectRoot(Path.GetDirectoryName(path)!);

    private static bool ReadFreestandingTarget(string? projectRoot)
    {
        if (projectRoot is null)
            return false;
        try
        {
            return ProjectManifest.Load(Path.Combine(projectRoot, ProjectManifest.ManifestFileName)).IsFreestanding;
        }
        catch (ProjectManifestException)
        {
            return false;
        }
    }

    private static string? FindProjectRoot(string directory)
    {
        try
        {
            string? manifest = ProjectManifest.FindNearest(directory);
            return manifest is null ? null : Path.GetDirectoryName(manifest);
        }
        catch (ProjectManifestException)
        {
            return null;
        }
    }
}
