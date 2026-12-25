using System.Diagnostics.CodeAnalysis;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private bool CanRunProject => workspaceProjectRoot is not null || CanRunCurrentDocument;

    private bool CanRunCurrentDocument => activeDocument is { } document && HasArcticSource(document);

    private sealed record WorkspaceEntry(string Path, EditorDocument? OpenDocument, DiskDocumentContents? DiskContents)
    {
        internal string Source => OpenDocument?.Editor.Text ?? DiskContents!.Source;
    }

    private WorkspaceEntry? ReadWorkspaceEntry(string root, string title, string? preferredEntry = null)
    {
        string? path = preferredEntry ?? ProjectWorkspace.FindSourcePath(root);
        if (path is null)
        {
            // A draft created by the Designer can have its project path before its first save.
            foreach (string folder in new[] { root, Path.Combine(root, ProjectWorkspace.SourceDirectoryName) })
            {
                string candidate = Path.Combine(folder, ProjectWorkspace.MainFileName);
                if (FindOpenDocument(candidate) is { IsDirty: true } draft)
                    return new WorkspaceEntry(candidate, draft, null);
            }

            MessageBox.Show(this, "Projekt potrebuje datoteko main.arcticc ali src\\main.arcticc.", title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        if (FindOpenDocument(path) is { } open)
            return new WorkspaceEntry(path, open, null);

        try { return new WorkspaceEntry(path, null, ReadDiskDocument(path)); }
        catch (Exception exception) when (IsFileError(exception))
        {
            ShowFileError("Zagonske datoteke ni bilo mogoče odpreti.", exception);
            return null;
        }
    }

    private bool TryReadSelectedProjectTarget(string title, out bool freestanding)
    {
        freestanding = false;
        if (workspaceProjectRoot is not { } root)
            return true;

        try
        {
            freestanding = ProjectManifest.Load(Path.Combine(root, ProjectManifest.ManifestFileName)).IsFreestanding;
        }
        catch (Exception exception) when (IsFileError(exception) || exception is ProjectManifestException)
        {
            MessageBox.Show(this, $"Projekta ni bilo mogoče prebrati.\n\n{exception.Message}", title,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        SetWorkspaceProjectRoot(root, freestanding);
        return true;
    }

    private bool TryResolveProjectEntry(string actionTitle, [NotNullWhen(true)] out EditorDocument? document, string? preferredEntry = null)
    {
        document = null;
        if (!TryReadSelectedProjectTarget(actionTitle, out bool freestanding) || freestanding)
            return false;

        if (workspaceProjectRoot is { } root)
        {
            if (ReadWorkspaceEntry(root, actionTitle, preferredEntry) is not { } entry)
                return false;

            document = entry.OpenDocument ?? AddDocument(entry.Source, entry.Path,
                diskBaseline: entry.DiskContents!.Stamp, activate: false);
            return true;
        }

        if (CanRunCurrentDocument)
            document = activeDocument;
        return document is not null;
    }

    private async Task RunWorkspaceAsync(bool browserPreview = false, bool debugInterpreter = false)
    {
        if (!CanStartProgram)
            return;

        if (workspaceProjectRoot is not { } root)
        {
            if (!browserPreview)
                await RunCurrentDocumentAsync();
            return;
        }

        const string title = "Zagon projekta";
        if (!TryReadSelectedProjectTarget(title, out bool freestanding))
            return;

        if (!browserPreview && runProfiles.Active is { } profile)
        {
            if (!AvailableRunProfileTargets().Contains(profile.Target))
            {
                MessageBox.Show(this, "Izbrani profil ni na voljo za trenutni tip projekta. Izberi drug profil zagona.", title,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!profile.TryResolve(root, out string? preferredEntry, out string directory) || !Directory.Exists(directory))
            {
                MessageBox.Show(this, "Preveri pot in delovno mapo izbranega profila.", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            switch (profile.Target)
            {
                case ProjectRunTarget.Interpreter when debugInterpreter:
                    await RunDebugAsync(sourceDebug: true, preferredEntry, directory, profile.Arguments);
                    return;
                case ProjectRunTarget.Interpreter:
                    await RunInterpreterEntryAsync(root, title, preferredEntry, directory, profile.Arguments);
                    return;
                case ProjectRunTarget.NativeDebug:
                    await RunDebugAsync(sourceDebug: false, preferredEntry, directory, profile.Arguments, profile.Architecture);
                    return;
                case ProjectRunTarget.KernelDebug:
                    await RunKernelDebugAsync(root);
                    return;
                case ProjectRunTarget.NativeBuild:
                    await BuildDocumentAsync(preferredEntry, profile.DebugBuild, profile.Architecture);
                    return;
                case ProjectRunTarget.Tests:
                    await RunProjectTestsAsync(suitePath: preferredEntry);
                    return;
                case ProjectRunTarget.SystemBrowser:
                    browserPreview = true;
                    break;
            }
        }

        if (freestanding && !browserPreview)
        {
            PreviewSession session = BeginPreview(root, PreviewTarget.Qemu);
            if (PrepareProjectInputsForDisk(root, title, requiredFreestanding: true))
                await RunFreestandingPreviewAsync(root, session);
            else
                UpdatePreview(session, PreviewPhase.Stopped, "Priprava predogleda je bila prekinjena.");
            return;
        }

        if (VisualProjectRoot is not null)
        {
            using var hosting = new VisualHostDialog(loopbackOnly: browserPreview);
            if (hosting.ShowDialog(this) != DialogResult.OK)
                return;

            var preview = new VisualPreview(root, hosting.Address, hosting.Port, hosting.OpenBrowser);
            PreviewSession session = BeginPreview(root, freestanding ? PreviewTarget.SystemBrowser : PreviewTarget.HostedBrowser);
            if (!PrepareProjectInputsForDisk(root, title, freestanding))
            {
                UpdatePreview(session, PreviewPhase.Stopped, "Priprava predogleda je bila prekinjena.");
                return;
            }
            if (freestanding)
                await RunFreestandingPreviewAsync(root, session, preview);
            else
                await RunHostedAsync(new EditorRun(preview), session, preview.OpenBrowser);
            return;
        }

        if (!browserPreview)
            await RunInterpreterEntryAsync(root, title, preferredEntry: null, directory: root, arguments: null);
    }

    private async Task RunInterpreterEntryAsync(string root, string title, string? preferredEntry, string directory,
        IReadOnlyList<string>? arguments)
    {
        if (ReadWorkspaceEntry(root, title, preferredEntry) is { } entry)
            await RunHostedAsync(new EditorRun(entry.Source, entry.Path, workingDirectory: directory, arguments));
    }

    private async Task RunCurrentDocumentAsync(bool safe = false)
    {
        if (!CanStartProgram)
            return;

        if (!CanRunCurrentDocument)
        {
            status.Text = "Za samostojen zagon odpri datoteko .arcticc.";
            return;
        }

        if (safe)
        {
            if (documentPath is null)
            {
                status.Text = "Najprej shrani datoteko, da bo znana mapa za varni zagon.";
                return;
            }
            string root = Path.GetDirectoryName(Path.GetFullPath(documentPath))!;
            if (workspaceProjectRoot is { } project)
            {
                string relative = Path.GetRelativePath(project, documentPath);
                if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    root = project;
            }
            await RunHostedAsync(new EditorRun(editor.Text, documentPath, workingDirectory: root, safe: true));
            return;
        }

        if (ReadFreestandingTarget(FindDocumentProjectRoot(activeDocument)))
        {
            status.Text = "Za freestanding program uporabi zagon njegovega projekta.";
            return;
        }

        await RunHostedAsync(new EditorRun(editor.Text, documentPath));
    }
}
