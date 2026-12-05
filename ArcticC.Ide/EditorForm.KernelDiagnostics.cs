using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const string KernelDiagnosticsName = "Diagnostika jedra";
    private const string KernelDiagnosticsHint = "Zajemi ali odpri diagnostično poročilo jedra";
    private readonly IdeIconButton kernelDiagnosticsButton = MakeCommandButton(IdeIcon.Problems);

    private void ShowKernelDiagnostics()
    {
        if (IsDocumentLocked)
            return;

        string? root = workspaceIsFreestanding && CanStartProgram ? workspaceProjectRoot : null;
        string directory = workspaceProjectRoot ?? explorer.RootPath ?? ProjectDialogStyle.DefaultLocation;
        using var dialog = new KernelDiagnosticsDialog(root, directory, () => root is not null &&
            CanStartProgram && PrepareProjectInputsForDisk(root, KernelDiagnosticsName, requiredFreestanding: true));
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedLocation is { } location)
            OpenKernelDiagnosticSource(location);
    }

    private void OpenKernelDiagnosticSource(FreestandingDiagnosticLocation location)
    {
        if (workspaceProjectRoot is { } root && IsLocalProjectDiagnosticSource(root, location.Path))
        {
            try
            {
                DiskDocumentContents disk = ReadDiskDocument(location.Path);
                if (string.Equals(disk.Stamp.Hash, location.Sha256, StringComparison.Ordinal))
                {
                    EditorDocument? document = FindOpenDocument(location.Path);
                    if (document is null || string.Equals(document.Editor.Text.ReplaceLineEndings("\n"),
                        location.Text.ReplaceLineEndings("\n"), StringComparison.Ordinal))
                    {
                        document ??= AddDocument(disk.Source, location.Path, diskBaseline: disk.Stamp, activate: false);
                        SelectDocumentTab(document);
                        FocusDiagnosticLine(document.Editor, location.Line);
                        status.Text = $"Diagnostika · {Path.GetFileName(location.Path)}:{location.Line}";
                        return;
                    }
                }
            }
            catch (Exception exception) when (IsFileError(exception)) { }
        }

        using var captured = new Form
        {
            Text = $"Zajeta izvorna koda · {Path.GetFileName(location.Path)}:{location.Line}",
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, ClientSize = new Size(850, 530),
        };
        ProjectDialogStyle.Apply(captured);
        var source = new RichTextBox
        {
            Text = location.Text, AccessibleName = "Zajeta izvorna koda", Dock = DockStyle.Fill,
            ReadOnly = true, WordWrap = false, HideSelection = false,
            BackColor = ProjectDialogStyle.Surface, ForeColor = TextColor, BorderStyle = BorderStyle.None,
        };
        using var font = new Font("Consolas", 11);
        source.Font = font;
        captured.Controls.Add(source);
        captured.Shown += (_, _) => FocusDiagnosticLine(source, location.Line);
        captured.ShowDialog(this);
    }

    private static void FocusDiagnosticLine(RichTextBox source, int line)
    {
        int first = source.GetFirstCharIndexFromLine(line - 1);
        if (first < 0)
            return;
        source.Focus();
        source.Select(first, 0);
        source.ScrollToCaret();
    }

    private static bool IsLocalProjectDiagnosticSource(string root, string source)
    {
        if (!Path.IsPathFullyQualified(source) || source.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(source), ".arcticc", StringComparison.OrdinalIgnoreCase) ||
            !ProjectEntries.ContainsPath(root, source, isFolder: true))
            return false;

        try
        {
            string path = root;
            foreach (string part in Path.GetRelativePath(root, source).Split(Path.DirectorySeparatorChar))
            {
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    return false;
            }
            return File.Exists(path);
        }
        catch (Exception exception) when (IsFileError(exception)) { return false; }
    }
}
