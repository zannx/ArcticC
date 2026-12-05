using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int ReferenceDisplayLimit = 1000;
    private bool CanFindReferences => !IsDocumentLocked && HasArcticSource(activeDocument);

    private void RenameSourceSymbol()
    {
        if (!CanFindReferences)
            return;

        EditorDocument origin = activeDocument;
        string source = origin.Editor.Text;
        string? path = origin.FilePath;
        HideModuleHints();
        using var dialog = new SymbolRenameDialog(source, path, origin.Editor.SelectionStart,
            ReadFreestandingTarget(FindDocumentProjectRoot(path)));
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.UpdatedSource is not { } updated ||
            !ReferenceEquals(activeDocument, origin) || origin.Editor.Text != source || origin.FilePath != path || IsDocumentLocked)
            return;

        origin.Editor.ApplySourceEdit(updated);
        origin.Editor.Select(dialog.UpdatedSelection, dialog.UpdatedSelectionLength);
        origin.Editor.Focus();
        origin.Editor.ScrollToCaret();
        status.Text = "Preimenovanje je v urejevalniku. Shrani ga s Ctrl+S.";
    }

    private async Task FindReferencesAsync()
    {
        if (!CanFindReferences)
            return;

        EditorDocument origin = activeDocument;
        string source = origin.Editor.Text;
        string? path = origin.FilePath;
        int caret = origin.Editor.SelectionStart;
        int selectionLength = origin.Editor.SelectionLength;
        string? projectRoot = FindDocumentProjectRoot(path);
        string? searchRoot = projectRoot ?? (path is not null && explorer.RootPath is { } folder &&
            ProjectEntries.ContainsPath(folder, path, isFolder: true) ? folder : null);
        Dictionary<string, string> buffers = CaptureOpenSourceBuffers();
        HideModuleHints();
        status.Text = "Iščem uporabe simbola …";
        using var work = new CancellationTokenSource();
        definitionWork?.Cancel();
        definitionWork = work;
        CancellationToken token = work.Token;
        try
        {
            var scan = await Task.Run(() =>
            {
                bool limited = false;
                var files = new List<string>();
                if (searchRoot is not null)
                {
                    files.AddRange(CollectQuickOpenFiles(searchRoot, token, out limited)
                        .Where(file => Path.GetExtension(file).Equals(".arcticc", StringComparison.OrdinalIgnoreCase)));
                    files.AddRange(buffers.Keys.Where(file => ProjectEntries.ContainsPath(searchRoot, file, isFolder: true)));
                }
                SourceReferenceSearchResult? result = SourceNavigation.FindReferences(source, path, caret, buffers, files,
                    ReadFreestandingTarget(projectRoot), token);
                return (Result: result, Limited: limited);
            }, token);

            if (token.IsCancellationRequested || IsDisposed || Disposing || IsDocumentLocked ||
                !ReferenceEquals(activeDocument, origin) || !string.Equals(origin.FilePath, path, StringComparison.OrdinalIgnoreCase) ||
                origin.Editor.Text != source || origin.Editor.SelectionStart != caret || origin.Editor.SelectionLength != selectionLength ||
                !OpenSourceBuffersMatch(buffers))
                return;

            if (scan.Result is not { } found)
            {
                status.Text = "Na tem mestu ni mogoče določiti funkcije ali konstruktorja.";
                return;
            }

            definitionWork = null;
            ShowReferenceResults(found, scan.Limited, searchRoot, origin);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!IsDisposed && !Disposing && ReferenceEquals(definitionWork, work))
                status.Text = "Iskanje uporab je bilo prekinjeno.";
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            if (!IsDisposed && !Disposing && !token.IsCancellationRequested)
                status.Text = "Uporab simbola ni bilo mogoče prebrati.";
        }
        finally
        {
            if (ReferenceEquals(definitionWork, work))
                definitionWork = null;
        }
    }

    private void ShowReferenceResults(SourceReferenceSearchResult search, bool limited, string? root, EditorDocument origin)
    {
        var matches = new List<IdeQuickItem>();
        foreach (SourceReference reference in search.References.Take(ReferenceDisplayLimit))
        {
            SourceSpan span = reference.Span;
            string path = span.FilePath is { } file && Path.IsPathFullyQualified(file)
                ? (root is null ? Path.GetFileName(file) : Path.GetRelativePath(root, file)) : origin.DisplayName;
            string kind = reference.IsDeclaration ? "Definicija" : "Uporaba";
            string caption = $"{kind} · {path}:{span.Line}:{span.Column}";
            string context = ReferenceLine(reference);
            matches.Add(new(caption, context, reference.IsDeclaration ? IdeIcon.Definition : IdeIcon.Search, () =>
            {
                NavigationLocation previous = CaptureNavigationLocation(origin);
                if (NavigateToSourceLocation(span, reference.Length, origin, reference.SourceText))
                    RememberNavigationLocation(previous);
            }));
        }

        string summary = $"Uporabe simbola · {search.References.Count - 1}";
        if (limited || search.SkippedFiles > 0 || search.References.Count > ReferenceDisplayLimit)
            summary += " · nepopoln prikaz";
        status.Text = summary;
        using var picker = new IdeQuickPicker(summary, "Filtriraj po datoteki ali kodi", matches);
        if (picker.ShowDialog(this) == DialogResult.OK && picker.SelectedItem is { Enabled: true } item)
            item.Execute();
    }

    private static string ReferenceLine(SourceReference reference)
    {
        ReadOnlySpan<char> source = reference.SourceText.AsSpan();
        int position = Math.Clamp(PositionFromSpan(reference.SourceText, reference.Span), 0, source.Length);
        int start = source[..position].LastIndexOfAny('\r', '\n') + 1;
        int end = source[position..].IndexOfAny('\r', '\n');
        int length = (end < 0 ? source.Length : position + end) - start;
        return ProjectSearchPreview(source.Slice(start, length), position - start).Trim();
    }
}
