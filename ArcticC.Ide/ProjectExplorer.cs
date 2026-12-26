using System.ComponentModel;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class ProjectExplorer : UserControl
{
    private readonly TreeView tree;
    private readonly Button chooseFolder;
    private readonly Button refreshButton;
    private readonly Label emptyHint;
    private readonly ToolTip actionTips = new() { InitialDelay = 700, ReshowDelay = 700 };
    private readonly ContextMenuStrip entryMenu = new();
    private readonly ToolStripSeparator entryActionSeparator = new();
    private readonly IdeMenuItem newOsApplicationItem = new("Nova OS aplikacija…", IdeIcon.SystemImage) { Available = false };
    private readonly IdeMenuItem publishItem = new("Objavi projekt na GitHubu …", IdeIcon.Upload) { Available = false };
    private readonly IdeMenuItem cutItem = new("Izreži", IdeIcon.Cut);
    private readonly IdeMenuItem copyItem = new("Kopiraj", IdeIcon.Copy);
    private readonly IdeMenuItem pasteItem = new("Prilepi", IdeIcon.Paste);
    private readonly IdeMenuItem renameItem = new("Preimenuj", IdeIcon.Rename);
    private readonly IdeMenuItem deleteItem = new("Izbriši", IdeIcon.Trash);
    private DirectoryNode? root;
    private TreeNode? contextNode;
    private ClipboardEntry? clipboard;
    private bool transferInProgress;
    private string? documentPath;
    private int selectionRevision;

    internal ProjectExplorer(Color canvas, Color panelColor, Color textColor, Color mutedText, Color border)
    {
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BackColor = panelColor;

        var title = new Label
        {
            Text = "Raziskovalec",
            Dock = DockStyle.Fill,
            ForeColor = textColor,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        chooseFolder = MakeButton(IdeIcon.OpenFile, "Odpri mapo", panelColor, textColor, border);
        chooseFolder.Click += (_, _) => FolderRequested?.Invoke();
        actionTips.SetToolTip(chooseFolder, "Odpri mapo projekta");
        refreshButton = MakeButton(IdeIcon.Refresh, "Osveži", panelColor, textColor, border);
        refreshButton.Enabled = false;
        refreshButton.Click += (_, _) => RefreshTree();
        actionTips.SetToolTip(refreshButton, "Osveži drevo projekta");

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            WrapContents = false,
        };
        actions.Controls.Add(chooseFolder);
        actions.Controls.Add(refreshButton);

        tree = new TreeView
        {
            AccessibleName = "Datoteke projekta",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            BorderStyle = BorderStyle.None,
            BackColor = canvas,
            ForeColor = textColor,
            LineColor = border,
            HideSelection = false,
            ShowNodeToolTips = true,
            Visible = false,
        };
        tree.BeforeExpand += (_, args) =>
        {
            if (args.Node is DirectoryNode folder)
                _ = LoadChildrenAsync(folder);
        };
        tree.NodeMouseDoubleClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left && args.Node?.Tag is string path)
                FileActivated?.Invoke(path);
        };
        var newSourceItem = new IdeMenuItem("Nova datoteka .arcticc", IdeIcon.NewFile);
        newSourceItem.Click += async (_, _) => await CreateEntryAsync(isFolder: false);
        var newFolderItem = new IdeMenuItem("Nova mapa", IdeIcon.NewFolder);
        newFolderItem.Click += async (_, _) => await CreateEntryAsync(isFolder: true);
        entryMenu.Items.Add(newSourceItem);
        entryMenu.Items.Add(newFolderItem);
        entryMenu.Items.Add(newOsApplicationItem);
        entryMenu.Items.Add(publishItem);
        publishItem.Click += (_, _) =>
        {
            if (CanChangeEntries && PublishProjectAvailable?.Invoke() == true)
                PublishProjectRequested?.Invoke();
        };
        entryMenu.Items.AddRange([new ToolStripSeparator(), cutItem, copyItem, pasteItem, entryActionSeparator, renameItem, deleteItem]);
        newOsApplicationItem.Click += (_, _) =>
        {
            if (CanChangeEntries && OsApplicationCreationAvailable?.Invoke() == true &&
                contextNode is DirectoryNode folder && folder.TreeView == tree)
                OsApplicationRequested?.Invoke();
        };
        cutItem.Click += (_, _) => RememberEntry(move: true);
        copyItem.Click += (_, _) => RememberEntry(move: false);
        pasteItem.Click += async (_, _) => await PasteEntryAsync();
        renameItem.Click += (_, _) => RenameEntry();
        deleteItem.Click += (_, _) => DeleteEntry();
        tree.MouseUp += (_, args) =>
        {
            if (args.Button == MouseButtons.Right)
                ShowEntryMenu(tree.GetNodeAt(args.Location), args.Location);
        };
        tree.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Apps || (args.KeyCode == Keys.F10 && args.Shift))
            {
                args.SuppressKeyPress = true;
                TreeNode? node = tree.SelectedNode ?? root;
                ShowEntryMenu(node, node is null ? Point.Empty : new Point(node.Bounds.Left, node.Bounds.Bottom));
                return;
            }
            if (args.KeyCode != Keys.Enter)
                return;
            args.SuppressKeyPress = true;
            if (tree.SelectedNode?.Tag is string path)
                FileActivated?.Invoke(path);
            else if (tree.SelectedNode is DirectoryNode folder)
                folder.Toggle();
        };

        emptyHint = new Label
        {
            Text = "Odpri mapo ali datoteko ArcticC.",
            Dock = DockStyle.Fill,
            ForeColor = mutedText,
            BackColor = canvas,
            Padding = new(8),
        };
        var content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        content.Controls.Add(tree);
        content.Controls.Add(emptyHint);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new(6, 2, 6, 6),
            ColumnCount = 1,
            RowCount = 3,
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 30));
        layout.RowStyles.Add(new(SizeType.Absolute, 36));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(content, 0, 2);
        Controls.Add(layout);
    }

    internal event Action? FolderRequested;
    internal event Action? OsApplicationRequested;
    internal event Action? PublishProjectRequested;
    internal event Action<string>? FileActivated;
    internal event Action<string, string, bool>? EntryMoved;
    internal event Func<string, bool, bool>? EntryDeleteRequested;
    internal event Action? TransferStateChanged;

    internal string? RootPath => root?.DirectoryPath;
    internal bool IsTransferring => transferInProgress;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool EntryActionsEnabled { get; set; } = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool FolderSelectionEnabled
    {
        get => chooseFolder.Enabled;
        set => chooseFolder.Enabled = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? OsApplicationCreationAvailable { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? PublishProjectAvailable { get; set; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            actionTips.Dispose();
            entryMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    internal void SetRoot(string path)
    {
        string fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (string.Equals(fullPath, RootPath, StringComparison.OrdinalIgnoreCase))
            return;

        DirectoryNode newRoot = ReplaceRoot(fullPath);
        newRoot.Expand();
    }

    internal void SelectDocument(string? path)
    {
        documentPath = path;
        int revision = ++selectionRevision;
        if (root is not { } currentRoot || path is null)
        {
            tree.SelectedNode = null;
            return;
        }

        _ = SelectDocumentAsync(currentRoot, path, revision);
    }

    internal void RefreshAndReveal(string path) => RefreshTree(path);

    private void ShowEntryMenu(TreeNode? node, Point location)
    {
        if (!CanChangeEntries || root is null)
            return;

        contextNode = node is DirectoryNode || node?.Tag is string ? node : node?.Parent ?? root;
        newOsApplicationItem.Available = contextNode is DirectoryNode && OsApplicationCreationAvailable?.Invoke() == true;
        publishItem.Available = contextNode == root && PublishProjectAvailable?.Invoke() == true;
        bool editable = GetEditableEntry() is not null;
        cutItem.Available = copyItem.Available = editable;
        entryActionSeparator.Available = renameItem.Available = deleteItem.Available = editable;
        pasteItem.Enabled = clipboard is not null;
        selectionRevision++;
        tree.SelectedNode = contextNode;
        entryMenu.Show(tree, location);
    }

    private async Task CreateEntryAsync(bool isFolder)
    {
        if (!CanChangeEntries || ContextDirectory is not { } parent || parent.TreeView != tree)
            return;

        using var dialog = new NewExplorerEntryForm(parent.DirectoryPath, isFolder);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || dialog.ResultPath is not { } path)
            return;

        // Finish a pending directory read before changing its children so it cannot hide the new entry.
        await LoadChildrenAsync(parent);
        if (IsDisposed || parent.TreeView != tree)
            return;

        TreeNode node = InsertCreatedNode(parent, new DirectoryEntry(Path.GetFileName(path), path, isFolder));
        selectionRevision++;
        tree.SelectedNode = node;
        node.EnsureVisible();
        if (!isFolder)
            FileActivated?.Invoke(path);
    }

    private DirectoryEntry? GetEditableEntry()
    {
        if (!CanChangeEntries || contextNode is not { Parent: DirectoryNode } node || node.TreeView != tree)
            return null;

        return node switch
        {
            DirectoryNode folder => new DirectoryEntry(folder.Name, folder.DirectoryPath, IsDirectory: true),
            { Tag: string path } => new DirectoryEntry(node.Name, path, IsDirectory: false),
            _ => null,
        };
    }

    private bool CanChangeEntries => EntryActionsEnabled && !transferInProgress;

    private DirectoryNode? ContextDirectory => contextNode as DirectoryNode ?? contextNode?.Parent as DirectoryNode;

    private void RememberEntry(bool move)
    {
        if (GetEditableEntry() is { } entry)
            clipboard = new ClipboardEntry(entry, move);
    }

    private async Task PasteEntryAsync()
    {
        if (!CanChangeEntries || clipboard is not { } pending || ContextDirectory is not { } target || target.TreeView != tree)
            return;

        string? workspace = RootPath;
        DirectoryEntry source = pending.Entry;
        transferInProgress = true;
        UseWaitCursor = true;
        TransferStateChanged?.Invoke();
        try
        {
            string path = await Task.Run(() =>
                ProjectEntries.Transfer(source.Path, target.DirectoryPath, source.IsDirectory, pending.Move));
            if (IsDisposed)
                return;

            if (pending.Move)
            {
                clipboard = null;
                if (!string.Equals(path, source.Path, StringComparison.Ordinal))
                    ApplyMove(source, path);
            }
            else if (string.Equals(RootPath, workspace, StringComparison.OrdinalIgnoreCase))
            {
                RefreshTree(path);
            }
        }
        catch (Exception exception) when (ProjectDialogStyle.IsProjectError(exception))
        {
            if (!IsDisposed && FindForm() is { } owner)
                MessageBox.Show(owner, exception.Message, "Prilepi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            transferInProgress = false;
            if (!IsDisposed)
            {
                UseWaitCursor = false;
                TransferStateChanged?.Invoke();
            }
        }
    }

    private void RenameEntry()
    {
        if (GetEditableEntry() is not { } entry)
            return;

        using var dialog = new NewExplorerEntryForm(Path.GetDirectoryName(entry.Path)!, entry.IsDirectory, entry.Path);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || dialog.ResultPath is not { } path ||
            string.Equals(path, entry.Path, StringComparison.Ordinal))
            return;

        ApplyMove(entry, path);
    }

    private void ApplyMove(DirectoryEntry entry, string path)
    {
        if (clipboard is { } cached && ProjectEntries.ContainsPath(entry.Path, cached.Entry.Path, entry.IsDirectory))
        {
            string newPath = entry.IsDirectory
                ? Path.GetFullPath(Path.GetRelativePath(entry.Path, cached.Entry.Path), path)
                : path;
            clipboard = cached with { Entry = cached.Entry with { Name = Path.GetFileName(newPath), Path = newPath } };
        }

        EntryMoved?.Invoke(entry.Path, path, entry.IsDirectory);
        RefreshTree(path, entry.IsDirectory ? expandedPath =>
            ProjectEntries.ContainsPath(entry.Path, expandedPath, isFolder: true)
                ? Path.GetFullPath(Path.GetRelativePath(entry.Path, expandedPath), path)
                : expandedPath : null);
    }

    private void DeleteEntry()
    {
        if (GetEditableEntry() is not { } entry || EntryDeleteRequested?.Invoke(entry.Path, entry.IsDirectory) != true)
            return;

        if (clipboard is { } cached && ProjectEntries.ContainsPath(entry.Path, cached.Entry.Path, entry.IsDirectory))
            clipboard = null;
        RefreshTree(Path.GetDirectoryName(entry.Path), entry.IsDirectory ? expandedPath =>
            ProjectEntries.ContainsPath(entry.Path, expandedPath, isFolder: true) ? null : expandedPath : null);
    }

    private static TreeNode InsertCreatedNode(DirectoryNode parent, DirectoryEntry entry)
    {
        if (parent.Nodes[entry.Name] is { } existing)
            return existing;

        int index = 0;
        foreach (TreeNode child in parent.Nodes)
        {
            if (child.Name.Length == 0)
            {
                child.Remove();
                break;
            }

            bool childIsDirectory = child is DirectoryNode;
            bool precedesEntry = childIsDirectory != entry.IsDirectory
                ? childIsDirectory
                : StringComparer.OrdinalIgnoreCase.Compare(child.Name, entry.Name) < 0;
            if (!precedesEntry)
                break;
            index++;
        }

        TreeNode node = CreateNode(entry);
        parent.Nodes.Insert(index, node);
        return node;
    }

    private async Task SelectDocumentAsync(DirectoryNode currentRoot, string path, int revision)
    {
        TreeNode? node = await FindNodeAsync(currentRoot, path, refreshIfMissing: true, revision);
        if (IsDisposed || root != currentRoot || selectionRevision != revision)
            return;

        tree.SelectedNode = node;
        node?.EnsureVisible();
    }

    private void RefreshTree() => RefreshTree(documentPath);

    private void RefreshTree(string? selectedPath, Func<string, string?>? adjustExpanded = null)
    {
        if (root is not { } currentRoot)
            return;

        var expanded = new List<string>();
        CollectExpandedFolders(currentRoot, expanded);
        DirectoryNode newRoot = ReplaceRoot(currentRoot.DirectoryPath);
        newRoot.Expand();
        _ = RestoreExpandedFoldersAsync(newRoot, adjustExpanded is null ? expanded : expanded.Select(adjustExpanded).OfType<string>());
        int revision = ++selectionRevision;
        if (selectedPath is not null)
            _ = SelectDocumentAsync(newRoot, selectedPath, revision);
    }

    private DirectoryNode ReplaceRoot(string path)
    {
        string name = Path.GetFileName(path);
        var newRoot = new DirectoryNode(path, name.Length == 0 ? path : name);
        root = newRoot;
        tree.Nodes.Clear();
        tree.Nodes.Add(newRoot);
        tree.Visible = true;
        emptyHint.Visible = false;
        refreshButton.Enabled = true;
        return newRoot;
    }

    private static void CollectExpandedFolders(DirectoryNode folder, List<string> expanded)
    {
        if (!folder.IsExpanded)
            return;

        expanded.Add(folder.DirectoryPath);
        foreach (TreeNode child in folder.Nodes)
        {
            if (child is DirectoryNode subfolder)
                CollectExpandedFolders(subfolder, expanded);
        }
    }

    private async Task RestoreExpandedFoldersAsync(DirectoryNode currentRoot, IEnumerable<string> expanded)
    {
        foreach (string path in expanded)
        {
            if (IsDisposed || root != currentRoot)
                return;

            if (await FindNodeAsync(currentRoot, path) is DirectoryNode folder &&
                !IsDisposed && root == currentRoot)
                folder.Expand();
        }
    }

    private async Task<TreeNode?> FindNodeAsync(DirectoryNode currentRoot, string path,
        bool refreshIfMissing = false, int? revision = null)
    {
        string relative = Path.GetRelativePath(currentRoot.DirectoryPath, path);
        if (relative == ".")
            return currentRoot;
        if (Path.IsPathRooted(relative))
            return null;

        string[] names = relative.Split(Path.DirectorySeparatorChar);
        if (names[0] == "..")
            return null;

        DirectoryNode folder = currentRoot;
        for (int index = 0; index < names.Length; index++)
        {
            bool alreadyLoaded = folder.Loading?.IsCompletedSuccessfully == true;
            await LoadChildrenAsync(folder);
            if (IsDisposed || root != currentRoot || (revision is int expected && selectionRevision != expected))
                return null;

            TreeNode? child = folder.Nodes.Find(names[index], searchAllChildren: false).FirstOrDefault();
            if (child is null && refreshIfMissing && alreadyLoaded)
            {
                await LoadChildrenAsync(folder, refresh: true);
                if (IsDisposed || root != currentRoot || (revision is int refreshed && selectionRevision != refreshed))
                    return null;
                child = folder.Nodes.Find(names[index], searchAllChildren: false).FirstOrDefault();
            }
            if (child is null)
                return null;

            folder.Expand();
            if (index == names.Length - 1)
                return child;
            if (child is not DirectoryNode subfolder)
                return null;

            folder = subfolder;
        }
        return null;
    }

    private Task LoadChildrenAsync(DirectoryNode folder, bool refresh = false)
    {
        if (folder.Loading is null || (refresh && folder.Loading.IsCompletedSuccessfully))
            folder.Loading = PopulateChildrenAsync(folder);
        return folder.Loading;
    }

    private async Task PopulateChildrenAsync(DirectoryNode folder)
    {
        (DirectoryEntry[] entries, string? message) = await Task.Run(() => ReadDirectory(folder.DirectoryPath));
        if (IsDisposed || folder.TreeView != tree)
            return;

        tree.BeginUpdate();
        try
        {
            folder.Nodes.Clear();
            foreach (DirectoryEntry entry in entries)
                folder.Nodes.Add(CreateNode(entry));
            if (message is not null)
                folder.Nodes.Add(new TreeNode(message) { ForeColor = emptyHint.ForeColor });
        }
        finally
        {
            tree.EndUpdate();
        }
    }

    private static TreeNode CreateNode(DirectoryEntry entry) => entry.IsDirectory
        ? new DirectoryNode(entry.Path, entry.Name)
        : new TreeNode(entry.Name) { Name = entry.Name, Tag = entry.Path, ToolTipText = entry.Path };

    private static (DirectoryEntry[], string?) ReadDirectory(string path)
    {
        try
        {
            var options = new EnumerationOptions
            {
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            };
            DirectoryEntry[] entries = new DirectoryInfo(path).EnumerateFileSystemInfos("*", options)
                .Where(entry => entry is DirectoryInfo ||
                    string.Equals(entry.Extension, ".arcticc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(entry.Extension, ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase))
                .Select(entry => new DirectoryEntry(entry.Name, entry.FullName, entry is DirectoryInfo))
                .OrderByDescending(entry => entry.IsDirectory)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return (entries, entries.Length == 0 ? "Ni map ali datotek ArcticC." : null);
        }
        catch (DirectoryNotFoundException)
        {
            return ([], "Mapa ne obstaja.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ([], "Mapa ni dostopna.");
        }
    }

    private static IdeIconButton MakeButton(IdeIcon icon, string label, Color panelColor, Color textColor, Color border)
    {
        var result = new IdeIconButton(icon)
        {
            AccessibleName = label,
            Size = new Size(36, 31),
            Margin = new(1, 0, 3, 5),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = panelColor,
            ForeColor = textColor,
        };
        result.FlatAppearance.BorderColor = border;
        return result;
    }

    private sealed class DirectoryNode : TreeNode
    {
        internal DirectoryNode(string path, string name) : base(name)
        {
            DirectoryPath = path;
            Name = name;
            ToolTipText = path;
            Nodes.Add(new TreeNode("Nalaganje …"));
        }

        internal string DirectoryPath { get; }
        internal Task? Loading { get; set; }
    }

    private sealed record DirectoryEntry(string Name, string Path, bool IsDirectory);
    private sealed record ClipboardEntry(DirectoryEntry Entry, bool Move);
}

internal sealed class IdeMenuItem : ToolStripMenuItem
{
    private Bitmap? glyph;

    internal IdeMenuItem(string text, IdeIcon icon) : base(text)
    {
        glyph = IdeIconButton.CreateImage(icon, 16, SystemColors.MenuText);
        Image = glyph;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && glyph is not null)
        {
            Image = null;
            glyph.Dispose();
            glyph = null;
        }
        base.Dispose(disposing);
    }
}
