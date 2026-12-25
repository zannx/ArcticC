using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int QuickOpenMaximumEntries = 20_000;
    private const int QuickOpenMaximumFiles = 4_000;
    private const FileAttributes QuickOpenExcludedAttributes =
        FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Device;

    private static readonly HashSet<string> QuickOpenBuildDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "build", "dist", "out", "publish", "TestResults", "node_modules",
    };

    private void ShowQuickOpen()
    {
        if (IsDocumentLocked)
            return;

        string? root = workspaceProjectRoot ?? explorer.RootPath;
        var openPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var openTabs = new List<IdeQuickItem>();
        foreach (EditorDocument document in OpenDocuments.OrderBy(document => document != activeDocument))
        {
            string? path = document.FilePath;
            if (path is not null)
                openPaths.Add(path);
            string state = document.IsDirty ? "Neshranjeno" : "Odprt zavihek";
            string detail = path is null ? state : GetQuickOpenDetail(root, path) + " · " + state;
            openTabs.Add(new IdeQuickItem(document.DisplayName, detail, QuickOpenIcon(path), () => SelectDocumentTab(document)));
        }

        using var picker = new IdeQuickPicker("Hitro odpiranje", "Poišči datoteko po imenu ali poti", openTabs, loading: root is not null);
        using var scan = new CancellationTokenSource();
        if (root is not null)
        {
            CancellationToken cancellation = scan.Token;
            picker.Shown += async (_, _) =>
            {
                try
                {
                    IReadOnlyList<string> files = await Task.Run(() => CollectQuickOpenFiles(root, cancellation, out _), cancellation);
                    if (cancellation.IsCancellationRequested || picker.IsDisposed || picker.Disposing)
                        return;

                    IdeQuickItem[] diskFiles = files.Where(path => !openPaths.Contains(path))
                        .Select(path => new IdeQuickItem(Path.GetFileName(path), GetQuickOpenDetail(root, path),
                            QuickOpenIcon(path), () => OpenPath(path)))
                        .ToArray();
                    picker.SetItems([.. openTabs, .. diskFiles], "V projektu ni datotek ArcticC.");
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
            };
        }

        DialogResult result = picker.ShowDialog(this);
        scan.Cancel();
        if (result == DialogResult.OK && !IsDocumentLocked && picker.SelectedItem is { Enabled: true } item)
            item.Execute();
    }

    private static string GetQuickOpenDetail(string? root, string path) =>
        root is not null && ProjectEntries.ContainsPath(root, path, isFolder: true)
            ? Path.GetRelativePath(root, path)
            : path;

    private static IdeIcon QuickOpenIcon(string? path)
    {
        if (path is null)
            return IdeIcon.NewFile;
        if (string.Equals(Path.GetExtension(path), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase))
            return IdeIcon.Designer;
        return IsQuickOpenManifest(path) ? IdeIcon.Project : IdeIcon.NewFile;
    }

    private static List<string> CollectQuickOpenFiles(string root, CancellationToken cancellation, out bool scanLimited,
        bool requireComplete = false)
    {
        var files = new List<string>();
        var pendingDirectories = new Queue<string>();
        pendingDirectories.Enqueue(root);
        int remainingEntries = QuickOpenMaximumEntries;
        var options = new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = !requireComplete,
        };

        while (pendingDirectories.TryDequeue(out string? directory) &&
            remainingEntries > 0 && files.Count < QuickOpenMaximumFiles)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                if ((File.GetAttributes(directory) & (FileAttributes.Directory | QuickOpenExcludedAttributes)) != FileAttributes.Directory)
                    continue;

                foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (remainingEntries == 0 || files.Count == QuickOpenMaximumFiles)
                        break;
                    remainingEntries--;
                    if (entry.Name.StartsWith('.') || (entry.Attributes & QuickOpenExcludedAttributes) != 0)
                        continue;

                    if (entry is DirectoryInfo)
                    {
                        if (!QuickOpenBuildDirectories.Contains(entry.Name) &&
                            (!requireComplete || !File.Exists(Path.Combine(entry.FullName, ProjectManifest.ManifestFileName))))
                            pendingDirectories.Enqueue(entry.FullName);
                    }
                    else if (IsQuickOpenSource(entry.Name))
                    {
                        files.Add(entry.FullName);
                    }
                }
            }
            catch (Exception exception) when (!requireComplete && exception is IOException or UnauthorizedAccessException)
            {
                // Continue with folders that stayed available during the search.
            }
        }

        scanLimited = pendingDirectories.Count > 0 || remainingEntries == 0 || files.Count == QuickOpenMaximumFiles;
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }

    private static bool IsQuickOpenSource(string path) =>
        IsQuickOpenManifest(path) ||
        string.Equals(Path.GetExtension(path), ".arcticc", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetExtension(path), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase);

    private static bool IsQuickOpenManifest(string path) =>
        string.Equals(Path.GetFileName(path), ProjectManifest.ManifestFileName, StringComparison.OrdinalIgnoreCase);
}
