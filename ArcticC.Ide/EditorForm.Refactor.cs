using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private void SaveAllDocuments()
    {
        if (IsDocumentLocked)
            return;
        foreach (EditorDocument document in OpenDocuments.Where(d => d.IsDirty).ToArray())
        {
            if (!SaveDocument(document))
                return;
        }
    }

    private async Task RefactorModuleAsync(bool move)
    {
        if (!CanFindReferences || documentPath is not { } path)
            return;
        string? root = FindDocumentProjectRoot(path) ?? explorer.RootPath;
        if (root is null || !ProjectEntries.ContainsPath(root, path, isFolder: true))
        {
            status.Text = "Najprej odpri projekt ali mapo z moduli.";
            return;
        }

        string title = move ? "Premakni funkcijo v modul" : "Samodejno uvozi simbol";
        EditorDocument origin = activeDocument;
        int caret = editor.SelectionStart;
        Dictionary<string, string> buffers = CaptureOpenSourceBuffers();
        using var work = new CancellationTokenSource();
        CancellationToken token = work.Token;
        definitionWork?.Cancel();
        HideModuleHints();

        bool Current() => !token.IsCancellationRequested && !IsDisposed && !Disposing && !IsDocumentLocked &&
            activeDocument == origin && documentPath == path && editor.SelectionStart == caret && OpenSourceBuffersMatch(buffers);

        try
        {
            definitionWork = work;
            status.Text = "Preverjam module …";
            var sources = await Task.Run(() => ReadModuleSources(root, buffers, move, token), token);
            if (!Current())
                return;
            definitionWork = null; // Opening a modal dialog deactivates the editor.
            string? destination = null;
            if (move)
            {
                var files = sources.Keys.Where(file => !StringComparer.OrdinalIgnoreCase.Equals(file, path))
                    .Select(file => new IdeQuickItem(Path.GetRelativePath(root, file), "Ciljni modul", IdeIcon.NewFile,
                        () => destination = file)).ToArray();
                if (files.Length == 0)
                    throw new ArgumentException("V Raziskovalcu najprej ustvari prazno datoteko .arcticc za ciljni modul.");
                using var picker = new IdeQuickPicker(title, "Izberi ciljno datoteko .arcticc", files);
                if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedItem is not { } choice)
                    return;
                choice.Execute();
            }

            definitionWork = work;
            IReadOnlyList<ModulePlan> options = await Task.Run<IReadOnlyList<ModulePlan>>(() =>
            {
                var project = new SourceNavigation.RefactorProject(sources, token);
                return destination is null ? project.AutoImports(path, caret) : [project.MoveFunction(path, caret, destination)];
            }, token);
            if (!Current())
                return;
            definitionWork = null;
            if (options.Count == 0)
                throw new ArgumentException("Ni ustreznega izvoza. Preveri ime, argumente in druge napake v datoteki.");
            ModulePlan plan = options[0];
            if (options.Count > 1)
            {
                var choices = options.Select(p => new IdeQuickItem(p.Name, Path.GetRelativePath(root, p.Target),
                    IdeIcon.Project, () => plan = p)).ToArray();
                using var picker = new IdeQuickPicker(title, "Več modulov ponuja simbol. Izberi uvoz.", choices);
                if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedItem is not { } choice)
                    return;
                choice.Execute();
            }

            if (plan.Changes.Count > ProjectSearchMaximumEditedFiles ||
                plan.Changes.Sum(c => c.Before.Length + c.After.Length) > ProjectSearchMaximumPreviewCharacters)
                throw new ArgumentException("Preveč sprememb za en predogled.");
            using var preview = new ModulePreviewDialog(title, root, plan);
            if (preview.ShowDialog(this) != DialogResult.OK || !Current())
                return;

            definitionWork = work;
            var latest = await Task.Run(() => ReadModuleSources(root, buffers, move, token), token);
            if (!Current())
                return;
            if (latest.Count != sources.Count || sources.Any(entry => latest.GetValueOrDefault(entry.Key) != entry.Value))
                throw new ArgumentException("Projekt se je spremenil. Ponovno odpri predogled.");

            // Stage every tab before editing any of them. Use the same change
            // tracking, encoding, undo and save-conflict paths as project search.
            var pending = new List<ProjectReplacement>();
            foreach (ModuleChange change in plan.Changes)
            {
                EditorDocument? document = FindOpenDocument(change.Path);
                if (!IsProjectSearchPath(root, change.Path, allowMissingFile: false) ||
                    (File.GetAttributes(change.Path) & FileAttributes.ReadOnly) != 0)
                    throw new ArgumentException($"Modul ni na voljo za urejanje: {Path.GetRelativePath(root, change.Path)}.");
                if (document is not null && documentDiskBaselines.TryGetValue(document, out var stamp) &&
                    ReadDiskStamp(change.Path).Hash != stamp.Hash)
                    throw new ArgumentException($"Najprej razreši spremembo na disku: {Path.GetRelativePath(root, change.Path)}.");
                DiskDocumentContents? disk = document is null ? ReadProjectSearchDocument(change.Path) : null;
                if (ProjectTextSearch.CanonicalSource(document?.Editor.Text ?? disk!.Source) != change.Before)
                    throw new ArgumentException("Vsebina modula se je spremenila. Ponovno odpri predogled.");
                pending.Add(new(document, disk, change.Path, change.After));
            }

            EditorDocument[] tabs = pending.Select(item => item.Document ?? AddDocument(item.Disk!.Source, item.Path,
                diskBaseline: item.Disk.Stamp, activate: false)).ToArray();
            for (int i = 0; i < tabs.Length; ++i)
                tabs[i].Editor.ApplySourceEdit(pending[i].Updated);
            SelectDocumentTab(FindOpenDocument(destination ?? path)!);
            editor.Focus();
            status.Text = $"Spremenjene datoteke: {pending.Count}. Shrani vse s Ctrl+Shift+S.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (ProjectDialogStyle.IsProjectError(error) || error is LanguageException)
        {
            if (Current())
            {
                string message = error is LanguageException e
                    ? $"{Path.GetFileName(e.Span.FilePath)} ({e.Span.Line}, {e.Span.Column})\n{e.Message}" : error.Message;
                MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        finally
        {
            if (ReferenceEquals(definitionWork, work))
                definitionWork = null;
            if (!IsDisposed && !Disposing && status.Text == "Preverjam module …")
                status.Text = "Spremembe niso bile uporabljene.";
        }
    }

    private static Dictionary<string, string> ReadModuleSources(string root,
        IReadOnlyDictionary<string, string> buffers, bool move, CancellationToken token)
    {
        string manifest = Path.Combine(root, ProjectManifest.ManifestFileName);
        if (File.Exists(manifest) && ProjectManifest.Load(manifest).IsFreestanding)
            throw new ArgumentException("Ta ukaz je na voljo v običajnih projektih ArcticC brez samostojnega jedra.");

        var files = CollectQuickOpenFiles(root, token, out bool limited, requireComplete: true);
        if (limited)
            throw new ArgumentException("Odpri manjšo mapo s celotnim projektom.");
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int remaining = 8 * 1024 * 1024;
        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();
            if (move && file.EndsWith(ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Projekt ima vizualne dogodke. Premik funkcije bi lahko prekinil povezavo.");
            if (!file.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!IsProjectSearchPath(root, file, allowMissingFile: false))
                throw new ArgumentException("Modula ni mogoče varno prebrati.");
            string source = buffers.TryGetValue(file, out string? open) ? open : ReadProjectSearchDocument(file).Source;
            remaining -= source.Length;
            if (remaining < 0 || sources.Count >= 512 || source.Length > 512_000)
                throw new ArgumentException("Projekt je prevelik za varen predogled.");
            sources.Add(file, ProjectTextSearch.CanonicalSource(source));
        }
        return sources;
    }
}
