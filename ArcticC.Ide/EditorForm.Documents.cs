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
            if (IsDocumentLocked && !selectingKernelDebugSource && args.TabPage != activeDocument.Page)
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

    private EditorDocument AddDocument(string source, string? path, bool initial = false, string? restoredName = null,
        bool forceVisualLayout = false, DiskDocumentStamp? diskBaseline = null, bool activate = true)
    {
        string untitledName = "Brez naslova";
        if (path is null && ++untitledDocumentNumber > 1)
            untitledName += $" {untitledDocumentNumber}";
        var document = new EditorDocument(source, path, restoredName ?? untitledName, initial, forceVisualLayout);
        if (diskBaseline is not null)
            documentDiskBaselines[document] = diskBaseline;
        AttachEditorModuleHints(document.Editor);
        document.DesignerSelected += () => RefreshVisualDesigner(document);
        document.WidgetDropped += (container, index, kind, documentPath) => AddVisualWidget(document, container, index, kind, documentPath);
        document.SelectionEditRequested += (ids, command) => EditVisualSelection(document, ids, command);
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
            TrackRecoveryChange(document);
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
        if (activate)
            SelectDocumentTab(document);
        return document;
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
        if (!selectingKernelDebugSource)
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
        ForgetRecovery(document);
        documentDiskBaselines.Remove(document);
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

            DiskDocumentContents contents = ReadDiskDocument(fullPath);
            EditorDocument? starter = documentTabs.TabPages.Count == 1 &&
                activeDocument is { IsInitial: true, IsDirty: false, FilePath: null } ? activeDocument : null;
            AddDocument(contents.Source, fullPath, diskBaseline: contents.Stamp);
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

        try
        {
            if (document.FilePath is not { } path)
                return SaveDocumentAs(document);

            DiskDocumentStamp observed = ReadDiskStamp(path);
            if (!documentDiskBaselines.TryGetValue(document, out DiskDocumentStamp? expected) || expected.Hash != observed.Hash)
                return ResolveDocumentConflict(document, path, observed);

            if (document.IsDirty || observed.Hash is null)
            {
                string text = document.Editor.Text.ReplaceLineEndings(document.Newline);
                if (!TryPublishDocument(path, text, expected, observed.Encoding ?? DocumentUtf8, out DiskDocumentStamp saved))
                    return ResolveDocumentConflict(document, path, saved);
                documentDiskBaselines[document] = saved;
            }
            return CompleteDocumentSave(document, path);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            ShowFileError("Datoteke ni bilo mogoče shraniti.", exception);
            return false;
        }
    }

    private bool SaveDocumentAs(EditorDocument document, string? copyOf = null)
    {
        string title = copyOf is null ? "Shrani datoteko ArcticC" : "Shrani kopijo";
        string extension = copyOf is null ? document.IsVisualLayout ? "arcticui" : "arcticc" :
            Path.GetExtension(copyOf).TrimStart('.');
        using var dialog = new SaveFileDialog
        {
            Filter = document.IsVisualLayout ? "Vizualna postavitev (*.arcticui)|*.arcticui" :
                extension.Equals("json", StringComparison.OrdinalIgnoreCase) ? "JSON (*.json)|*.json" : FileFilter,
            Title = title,
            InitialDirectory = copyOf is null ? explorer.RootPath ?? string.Empty : Path.GetDirectoryName(copyOf)!,
            DefaultExt = extension,
            FileName = copyOf is null ? string.Empty : Path.GetFileNameWithoutExtension(copyOf) + "-kopija" + Path.GetExtension(copyOf),
            AddExtension = true,
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return false;

        string path = Path.GetFullPath(dialog.FileName);
        if (FindOpenDocument(path) is { } other && other != document)
        {
            MessageBox.Show(this, "Datoteka je že odprta v drugem zavihku. Izberi drugo ime.",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        DiskDocumentStamp observed = ReadDiskStamp(path);
        if (copyOf is not null && (observed.Hash is not null || string.Equals(path, copyOf, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Za kopijo izberi novo ime. Zavihek in datoteka na disku sta ohranjena.",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (observed.Hash is not null &&
            MessageBox.Show(this, $"Ali želiš zamenjati obstoječo datoteko?\n\n{path}", title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return false;

        string text = document.Editor.Text.ReplaceLineEndings(document.Newline);
        var encoding = documentDiskBaselines.GetValueOrDefault(document)?.Encoding ?? observed.Encoding ?? DocumentUtf8;
        if (!TryPublishDocument(path, text, observed, encoding, out DiskDocumentStamp saved))
            throw new IOException("Med shranjevanjem se je ciljna datoteka spremenila ali je bila izbrisana. Zavihek je ohranjen.");

        documentDiskBaselines[document] = saved;
        return CompleteDocumentSave(document, path);
    }

    private bool CompleteDocumentSave(EditorDocument document, string path, string message = "Shranjeno")
    {
        document.FilePath = path;
        document.IsDirty = false;
        ForgetRecovery(document);
        UpdateDocumentLabel(document);
        if (document == activeDocument)
        {
            ScheduleDiagnostics();
            SyncExplorer(path);
            SetRunControls();
            status.Text = message;
        }
        RefreshVisualDesigner(document);
        return true;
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
