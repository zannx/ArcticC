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
    private readonly Button explorerButton = MakeButton("Raziskovalec");
    private readonly Button projectButton = MakeButton("Projekt");
    private bool explicitExplorerRoot;
    private string? workspaceProjectRoot;
    private bool workspaceIsFreestanding;
    private bool closeAfterExplorerTransfer;
    private string? OsApplicationProjectRoot => workspaceIsFreestanding && workspaceProjectRoot is { } root &&
        ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.DesktopLayoutFileName) is not null ? root : null;

    private Control CreateExplorerWorkspace(Control content)
    {
        explorer.FolderRequested += SelectExplorerFolder;
        explorer.OsApplicationRequested += CreateOsApplication;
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
        if (explorer.IsTransferring)
            return;

        using var dialog = new FolderBrowserDialog
        {
            Description = "Odpri mapo projekta",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = explorer.RootPath ??
                (documentPath is null ? string.Empty : Path.GetDirectoryName(documentPath)!),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        SetExplorerRoot(dialog.SelectedPath);
    }

    private void SelectProject()
    {
        if (IsDocumentLocked)
            return;

        using var start = new ProjectStartForm(allowStandaloneEditor: false);
        if (start.ShowDialog(this) == DialogResult.OK && start.SelectedProject is { } project)
            ApplyProject(project);
    }

    private void ApplyProject(ProjectWorkspace project)
    {
        explorerWorkspace.Panel1Collapsed = false;
        SetExplorerRoot(project.RootPath);
        if (project.StartupSourcePath is { } source)
            OpenPath(source);
        else if (documentPath is { } currentPath && !ProjectEntries.ContainsPath(project.RootPath, currentPath, isFolder: true))
            NewDocument();

        RecentProjects.Remember(project.ManifestPath);
        if (activeRun is null)
            status.Text = $"Projekt · {project.Name}";
    }

    private void SetExplorerRoot(string path)
    {
        explicitExplorerRoot = true;
        explorer.SetRoot(path);
        SetWorkspaceProjectRoot(FindProjectRoot(path));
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
                    ReloadOsApplicationProjectFile(document, path);

            if (explorer.RootPath is not { } explorerRoot ||
                !ProjectEntries.ContainsPath(explorerRoot, application.LayoutPath, isFolder: true))
                SetExplorerRoot(root);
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

    private void ReloadOsApplicationProjectFile(EditorDocument document, string path)
    {
        string source = File.ReadAllText(path);
        int selection = Math.Min(document.Editor.SelectionStart, source.Length);
        int length = Math.Min(document.Editor.SelectionLength, source.Length - selection);
        document.Editor.ApplySourceEdit(source);
        document.Editor.Select(selection, length);
        document.IsDirty = false;
        UpdateDocumentLabel(document);
        RefreshVisualDesigner(document);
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
        UpdateDocumentLabel(document);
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

    private void SyncExplorer(string? path)
    {
        if (path is not null && !explicitExplorerRoot)
        {
            string directory = Path.GetDirectoryName(path)!;
            string? projectRoot = FindProjectRoot(directory);
            if (projectRoot is not null || workspaceProjectRoot is not null || explorer.RootPath is not { } currentRoot ||
                !ProjectEntries.ContainsPath(currentRoot, path, isFolder: true))
                explorer.SetRoot(projectRoot ?? directory);
            SetWorkspaceProjectRoot(projectRoot);
        }

        explorer.SelectDocument(path);
    }

    private void SetWorkspaceProjectRoot(string? projectRoot)
    {
        if (IsPixelPreviewing && !string.Equals(workspaceProjectRoot, projectRoot, StringComparison.OrdinalIgnoreCase))
            StopProgram();

        workspaceProjectRoot = projectRoot;
        workspaceIsFreestanding = ReadFreestandingTarget(projectRoot);
        RestoreProjectBuildPreferences(projectRoot);
        UpdateBrowserPreviewControl();
        UpdateBuildControls();
    }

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
