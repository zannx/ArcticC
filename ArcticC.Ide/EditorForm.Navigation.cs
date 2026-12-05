using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private const int NavigationHistoryLimit = 48;
    private readonly List<NavigationLocation> navigationHistory = [];
    private CancellationTokenSource? definitionWork;

    private bool CanNavigateDefinition => !IsDocumentLocked && activeDocument is { } document &&
        (HasArcticSource(document) || document.IsVisualLayout);

    private sealed record NavigationLocation(WeakReference<EditorDocument> Document, string? FilePath, SourceSpan Span, int Length);
    private sealed record DesignerHandlerRequest(string LayoutPath, int Widget, string Name, bool ProcessWindow);

    private async Task NavigateToDefinitionAsync()
    {
        if (!CanNavigateDefinition)
            return;

        EditorDocument origin = activeDocument;
        string source = origin.Editor.Text;
        string? path = origin.FilePath;
        int caret = origin.Editor.SelectionStart;
        int selectionLength = origin.Editor.SelectionLength;
        DesignerHandlerRequest? designer = null;
        if (origin.IsVisualLayout)
        {
            designer = GetDesignerHandler(origin, source);
            if (designer is null)
            {
                status.Text = "V Oblikovalniku izberi gumb z obstoječim dogodkom.";
                return;
            }
        }

        HideModuleHints();
        Dictionary<string, string> openSources = CaptureOpenSourceBuffers();
        using var work = new CancellationTokenSource();
        definitionWork?.Cancel();
        definitionWork = work;
        CancellationToken token = work.Token;
        try
        {
            SourceDefinition? result = await Task.Run(() => designer is not null
                ? FindDesignerHandler(designer, openSources, token)
                : SourceNavigation.FindDefinition(source, path, caret, openSources,
                    ReadFreestandingTarget(FindDocumentProjectRoot(path)), token), token);

            if (token.IsCancellationRequested || IsDisposed || Disposing || IsDocumentLocked ||
                !ReferenceEquals(activeDocument, origin) || !string.Equals(origin.FilePath, path, StringComparison.OrdinalIgnoreCase) ||
                origin.Editor.Text != source || !OpenSourceBuffersMatch(openSources))
                return;
            if (designer is null && (origin.Editor.SelectionStart != caret || origin.Editor.SelectionLength != selectionLength) ||
                designer is not null && GetDesignerHandler(origin, source) != designer)
                return;

            if (result is null)
            {
                status.Text = "Za to mesto ni najdene definicije v izvorni kodi.";
                return;
            }

            NavigationLocation previous = CaptureNavigationLocation(origin);
            if (!NavigateToSourceLocation(result.Span, result.Length, origin, result.TargetText))
                return;

            if (!ReferenceEquals(origin, activeDocument) || editor.SelectionStart != caret)
                RememberNavigationLocation(previous);
            status.Text = $"Definicija · {activeDocument.DisplayName}:{result.Span.Line}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsFileError(exception) || exception is ProjectManifestException)
        {
            if (!token.IsCancellationRequested && !IsDisposed && !Disposing && ReferenceEquals(activeDocument, origin))
                status.Text = "Definicije ni bilo mogoče prebrati.";
        }
        finally
        {
            if (ReferenceEquals(definitionWork, work))
                definitionWork = null;
        }
    }

    private void RememberNavigationLocation(NavigationLocation previous)
    {
        if (navigationHistory.Count == NavigationHistoryLimit)
            navigationHistory.RemoveAt(0);
        navigationHistory.Add(previous);
    }

    private Dictionary<string, string> CaptureOpenSourceBuffers() => OpenDocuments
        .Where(document => document.FilePath is not null && HasArcticSource(document))
        .ToDictionary(document => document.FilePath!, document => document.Editor.Text, StringComparer.OrdinalIgnoreCase);

    private bool OpenSourceBuffersMatch(IReadOnlyDictionary<string, string> snapshot)
    {
        int count = 0;
        foreach (EditorDocument document in OpenDocuments)
        {
            if (document.FilePath is not { } path || !HasArcticSource(document))
                continue;
            if (!snapshot.TryGetValue(path, out string? text) || document.Editor.Text != text)
                return false;
            count++;
        }
        return count == snapshot.Count;
    }

    private static DesignerHandlerRequest? GetDesignerHandler(EditorDocument document, string source)
    {
        if (document.FilePath is not { } layoutPath || document.VisualEditor is not
            { ShowingDesigner: true, CurrentLayout: { } layout, Designer.SelectedWidget: { Kind: VisualWidgetKind.Button } widget } visual ||
            visual.LoadedSource != source)
            return null;

        string? handler = widget.FileDialog == VisualFileDialog.SaveAs ? layout.ManagedSaveHandler : widget.Handler;
        return string.IsNullOrEmpty(handler) ? null : new(layoutPath, widget.Id, handler, layout.Root.ProcessWindow);
    }

    private static SourceDefinition? FindDesignerHandler(DesignerHandlerRequest handler, IReadOnlyDictionary<string, string> openSources,
        CancellationToken token)
    {
        string? root = FindDocumentProjectRoot(handler.LayoutPath);
        if (root is null)
            return null;

        string codePath = handler.ProcessWindow ? ProjectWorkspace.ProcessSourcePath(handler.LayoutPath) : ProjectWorkspace.SourceFilePath(root);
        token.ThrowIfCancellationRequested();
        if (!openSources.TryGetValue(codePath, out string? source))
        {
            if (!File.Exists(codePath))
                return null;
            source = File.ReadAllText(codePath);
        }

        return SourceNavigation.FindHandlerDefinition(source, codePath, handler.Name, openSources,
            ReadFreestandingTarget(root), handler.ProcessWindow, token);
    }

    private bool NavigateToSourceLocation(SourceSpan span, int length, EditorDocument? document = null,
        string? expectedText = null, bool showMarkupSource = false)
    {
        if (IsDocumentLocked)
            return false;

        if (span.FilePath is { } path && !string.Equals(document?.FilePath, path, StringComparison.OrdinalIgnoreCase))
        {
            document = FindOpenDocument(path);
            if (document is null)
            {
                if (!Path.IsPathFullyQualified(path))
                    return false;
                if (expectedText is not null)
                {
                    DiskDocumentContents disk = ReadDiskDocument(path);
                    if (disk.Source != expectedText)
                    {
                        status.Text = "Ciljna datoteka se je spremenila. Ponovi iskanje definicije.";
                        return false;
                    }
                    document = AddDocument(disk.Source, path, diskBaseline: disk.Stamp);
                    expectedText = null; // RichEdit normalizes line endings on load.
                }
                else
                {
                    if (!OpenPath(path))
                        return false;
                    document = activeDocument;
                }
            }
        }

        document ??= activeDocument;
        string text = document.Editor.Text;
        if (expectedText is not null && text != expectedText)
        {
            status.Text = "Ciljna datoteka se je spremenila. Ponovi iskanje definicije.";
            return false;
        }

        HideModuleHints();
        SelectDocumentTab(document);
        if (showMarkupSource && document.VisualEditor?.ShowSource() == false)
            return false;
        int start = PositionFromSpan(text, span);
        if (!document.IsVisualLayout || document.VisualEditor is { ShowingDesigner: false })
        {
            editor.Focus();
            editor.Select(start, Math.Clamp(length, 0, text.Length - start));
            editor.ScrollToCaret();
        }
        return true;
    }

    private static NavigationLocation CaptureNavigationLocation(EditorDocument document)
    {
        SyntaxEditor source = document.Editor;
        int position = source.SelectionStart;
        int line = source.GetLineFromCharIndex(position);
        int column = position - Math.Max(0, source.GetFirstCharIndexFromLine(line));
        return new NavigationLocation(new WeakReference<EditorDocument>(document), document.FilePath,
            new SourceSpan(line + 1, column + 1), source.SelectionLength);
    }

    private void NavigateBack()
    {
        if (IsDocumentLocked)
            return;

        definitionWork?.Cancel();
        while (navigationHistory.Count > 0)
        {
            var location = navigationHistory[^1];
            navigationHistory.RemoveAt(navigationHistory.Count - 1);
            if (location.Document.TryGetTarget(out EditorDocument? document) && !document.Page.IsDisposed)
            {
                NavigateToSourceLocation(location.Span, location.Length, document);
                return;
            }
            if (location.FilePath is { } path && File.Exists(path) &&
                NavigateToSourceLocation(location.Span with { FilePath = path }, location.Length))
                return;
        }
    }
}
