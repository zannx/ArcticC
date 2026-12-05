using System.Text;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private readonly DocumentTabs documentTabs = new(Canvas, PanelColor, TextColor, MutedText, Accent, Border);
    private EditorDocument activeDocument = null!;
    private int untitledDocumentNumber;

    private SyntaxEditor editor => activeDocument.Editor;
    private string? documentPath => activeDocument.FilePath;

    private IEnumerable<EditorDocument> OpenDocuments =>
        documentTabs.TabPages.Cast<TabPage>().Select(page => (EditorDocument)page.Tag!);

    private void InitializeDocumentTabs()
    {
        documentTabs.Selecting += (_, args) =>
        {
            if (IsDocumentLocked && args.TabPage != activeDocument.Page)
                args.Cancel = true;
        };
        documentTabs.SelectedIndexChanged += (_, _) =>
        {
            if (!Disposing && !IsDisposed && documentTabs.SelectedTab?.Tag is EditorDocument document)
                ActivateDocument(document);
        };
        documentTabs.CloseRequested += page =>
        {
            if (page.Tag is EditorDocument document)
                CloseDocument(document);
        };
    }

    private void NewDocument() => AddDocument(string.Empty, path: null);

    private void AddDocument(string source, string? path, bool initial = false)
    {
        string untitledName = "Brez naslova";
        if (path is null && ++untitledDocumentNumber > 1)
            untitledName += $" {untitledDocumentNumber}";
        var document = new EditorDocument(source, path, untitledName, initial);
        AttachEditorModuleHints(document.Editor);
        document.DesignerSelected += () => RefreshVisualDesigner(document);
        document.WidgetDropped += (container, index, kind, documentPath) => AddVisualWidget(document, container, index, kind, documentPath);
        document.ButtonActivated += button => EditVisualButtonEvent(document, button);
        document.WidgetPropertyChanged += (id, property, value) => EditVisualWidgetProperty(document, id, property, value);
        document.WallpaperLayerChanged += (index, layer) => EditVisualWallpaperLayer(document, index, layer);
        document.Editor.TextChanged += (_, _) =>
        {
            if (!document.IsDirty)
            {
                document.IsDirty = true;
                UpdateDocumentLabel(document);
            }
            if (document != activeDocument)
                return;

            UpdateBreakpointLines();
            ScheduleHighlight();
            ScheduleModuleHints(textChanged: true);
            ScheduleDiagnostics();
        };
        document.Editor.SelectionChanged += (_, _) =>
        {
            if (document == activeDocument)
            {
                UpdatePosition();
                ScheduleModuleHints();
            }
        };
        document.Gutter.BreakpointClicked += line =>
        {
            if (document == activeDocument)
                ToggleBreakpoint(line);
        };

        documentTabs.TabPages.Add(document.Page);
        SelectDocumentTab(document);
    }

    private void SelectDocumentTab(EditorDocument document)
    {
        documentTabs.SelectedTab = document.Page;
        if (documentTabs.SelectedTab == document.Page)
        {
            ActivateDocument(document);
            document.FocusContents();
        }
    }

    private void ActivateDocument(EditorDocument document)
    {
        if (document == activeDocument)
            return;

        HideModuleHints();
        activeDocument?.Editor.SetDiagnosticRange(0, 0);
        activeDocument = document;
        HideDebugView();
        UpdateDebugGutter();
        UpdateDocumentLabel(document);
        UpdatePosition();
        ScheduleHighlight();
        ScheduleDiagnostics();
        SyncExplorer(document.FilePath);
        RefreshVisualDesigner(document);
        SetRunControls();
        document.FocusContents();
    }

    private void CycleDocumentTabs(int direction)
    {
        int count = documentTabs.TabPages.Count;
        if (IsDocumentLocked || count < 2)
            return;

        documentTabs.SelectedIndex = (documentTabs.SelectedIndex + direction + count) % count;
        activeDocument.FocusContents();
    }

    private void CloseDocument(EditorDocument document)
    {
        if (IsDocumentLocked || !ConfirmSave(document))
            return;

        if (document == activeDocument)
        {
            if (documentTabs.TabPages.Count == 1)
            {
                AddDocument(string.Empty, path: null, initial: true);
            }
            else
            {
                int index = documentTabs.TabPages.IndexOf(document.Page);
                int neighbor = index + 1 < documentTabs.TabPages.Count ? index + 1 : index - 1;
                documentTabs.SelectedIndex = neighbor;
            }
        }
        RemoveDocument(document);
    }

    private void RemoveDocument(EditorDocument document)
    {
        documentTabs.TabPages.Remove(document.Page);
        document.Page.Dispose();
    }

    private void OpenDocument()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = OpenFileFilter,
            Title = "Odpri datoteke ArcticC",
            InitialDirectory = explorer.RootPath ?? string.Empty,
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        foreach (string path in dialog.FileNames)
            OpenPath(path);
    }

    private EditorDocument? FindOpenDocument(string path) => OpenDocuments.FirstOrDefault(document =>
        string.Equals(document.FilePath, path, StringComparison.OrdinalIgnoreCase));

    private bool OpenPath(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (FindOpenDocument(fullPath) is { } existing)
            {
                SelectDocumentTab(existing);
                return true;
            }

            string source = File.ReadAllText(fullPath);
            EditorDocument? starter = documentTabs.TabPages.Count == 1 &&
                activeDocument is { IsInitial: true, IsDirty: false, FilePath: null } ? activeDocument : null;
            AddDocument(source, fullPath);
            if (starter is not null)
                RemoveDocument(starter);
            return true;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            ShowFileError("Datoteke ni bilo mogoče odpreti.", exception);
            return false;
        }
    }

    private bool SaveDocument() => SaveDocument(activeDocument);

    private bool SaveDocument(EditorDocument document)
    {
        if (!CommitVisualProperties(document))
            return false;

        string? path = document.FilePath;
        if (path is null)
        {
            using var dialog = new SaveFileDialog
            {
                Filter = document.IsVisualLayout ? "Vizualna postavitev (*.arcticui)|*.arcticui" : FileFilter,
                Title = "Shrani datoteko ArcticC",
                InitialDirectory = explorer.RootPath ?? string.Empty,
                DefaultExt = document.IsVisualLayout ? "arcticui" : "arcticc",
                AddExtension = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;
            path = dialog.FileName;
        }

        string? temporary = null;
        try
        {
            path = Path.GetFullPath(path);
            if (FindOpenDocument(path) is { } other && other != document)
            {
                MessageBox.Show(this, "Datoteka je že odprta v drugem zavihku. Izberi drugo ime.",
                    "Shrani datoteko ArcticC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            temporary = Path.Combine(Path.GetDirectoryName(path)!, $".arcticc-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(document.Editor.Text.ReplaceLineEndings(document.Newline));
            File.Move(temporary, path, overwrite: true);
            document.FilePath = path;
            document.IsDirty = false;
            UpdateDocumentLabel(document);
            if (document == activeDocument)
            {
                ScheduleDiagnostics();
                SyncExplorer(path);
                RefreshVisualDesigner(document);
                SetRunControls();
                status.Text = "Shranjeno";
            }
            return true;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            ShowFileError("Datoteke ni bilo mogoče shraniti.", exception);
            return false;
        }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception exception) when (IsFileError(exception)) { }
            }
        }
    }

    private bool ConfirmSave(EditorDocument document)
    {
        if (!CommitVisualProperties(document))
            return false;
        if (!document.IsDirty)
            return true;

        string name = document.FilePath ?? document.DisplayName;
        DialogResult answer = MessageBox.Show(this, $"Shranim spremembe?\n\n{name}",
            "ArcticC IDE", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer == DialogResult.No || (answer == DialogResult.Yes && SaveDocument(document));
    }

    private void UpdateDocumentLabel(EditorDocument document)
    {
        document.UpdateCaption();
        documentTabs.Invalidate();
        if (document == activeDocument)
            Text = $"ArcticC IDE — {document.Page.Text}";
    }
}
