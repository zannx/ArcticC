using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed partial class EditorForm
{
    private void RefreshVisualDesigner(EditorDocument document, int? selectWidget = null)
    {
        if (document.VisualEditor is not { } visual)
            return;

        visual.FormToggleRequested ??= () => ToggleVisualForm(document);
        string? root = document.FilePath is { } path ? FindProjectRoot(Path.GetDirectoryName(path)!) : null;
        bool supportsTerminal = ReadFreestandingTarget(root);
        string? terminalLayout = supportsTerminal && root is not null
            ? ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.LayoutFileName) : null;
        visual.RefreshSource(document.Editor.Text, document.FilePath ?? document.DisplayName, selectWidget,
            supportsTerminal, terminalLayout);
    }

    private void ToggleVisualForm(EditorDocument document)
    {
        if (IsDocumentLocked || document != activeDocument || document.VisualEditor is not { CanToggleForm: true } ||
            !CommitVisualProperties(document) || CurrentDesign(document) is not { } design)
            return;

        try
        {
            document.Editor.ApplySourceEdit(design.SetForm(design.Root.Kind != VisualWidgetKind.Form));
            RefreshVisualDesigner(document, design.Root.Id);
        }
        catch (VisualMarkupException exception)
        {
            ShowDesignerError("Postavitve ni bilo mogoče pretvoriti.", exception.Message);
        }
    }

    private VisualDesignerLayout? CurrentDesign(EditorDocument document, bool allowInactive = false)
    {
        if ((!allowInactive && document != activeDocument) || IsDocumentLocked || document.Page.IsDisposed ||
            document.VisualEditor is not { } visual)
            return null;

        if (visual.LoadedSource == document.Editor.Text)
            return visual.CurrentLayout;

        // The ids from a previously rendered layout do not identify nodes in a revised XML buffer.
        RefreshVisualDesigner(document);
        return null;
    }

    private void AddVisualWidget(EditorDocument document, int container, int index, VisualDesignerControl.ToolEntry tool)
    {
        if (!CommitVisualProperties(document) || CurrentDesign(document) is not { } design)
            return;

        try
        {
            document.Editor.ApplySourceEdit(design.Insert(container, index, tool.Kind, tool.DocumentPath, tool.NamedField));
            RefreshVisualDesigner(document, tool.Kind == VisualWidgetKind.Calendar ? container : null);
            if (tool.NamedField && document.VisualEditor?.CurrentLayout is { } updated)
                document.VisualEditor.Designer.RestoreSelection([updated.GetNode(container).Children[index].Id]);
        }
        catch (VisualMarkupException exception)
        {
            ShowDesignerError("Gradnika ni bilo mogoče dodati.", exception.Message);
        }
    }

    private void EditVisualSelection(EditorDocument document, int[] ids, VisualSelectionCommand command)
    {
        if (document.VisualEditor is not { ShowingDesigner: true } visual ||
            !CommitVisualProperties(document) || CurrentDesign(document) is not { } design)
            return;

        try
        {
            VisualSelectionEdit edit = design.EditSelection(ids, command);
            document.Editor.ApplySourceEdit(edit.Source);
            RefreshVisualDesigner(document, edit.Selection[0]);
            visual.Designer.RestoreSelection(edit.Selection);
        }
        catch (VisualMarkupException exception)
        {
            ShowDesignerError("Izbora ni bilo mogoče spremeniti.", exception.Message);
        }
    }

    private void EditVisualWidgetProperty(EditorDocument document, int id, VisualWidgetProperty property, string? value)
    {
        if (document.VisualEditor is not { } visual)
            return;
        if (CurrentDesign(document, allowInactive: true) is not { } design)
        {
            visual.Designer.ShowPropertyError("Spremembe ni bilo mogoče uporabiti. Znova izberi gradnik.");
            return;
        }

        try
        {
            document.Editor.ApplySourceEdit(design.UpdateProperty(id, property, value));
            RefreshVisualDesigner(document, id);
        }
        catch (VisualMarkupException exception)
        {
            visual.Designer.ShowPropertyError(exception.Message);
        }
    }

    private bool EditVisualWallpaperLayer(EditorDocument document, int index, VisualWallpaperLayer? layer)
    {
        if (IsDocumentLocked || document != activeDocument || document.VisualEditor is not { } visual ||
            !CommitVisualProperties(document) || CurrentDesign(document) is not { } design)
            return false;

        try
        {
            document.Editor.ApplySourceEdit(design.UpdateWallpaperLayer(index, layer));
            RefreshVisualDesigner(document, design.Root.Id);
            return true;
        }
        catch (VisualMarkupException exception)
        {
            visual.Designer.ShowPropertyError(exception.Message);
            return false;
        }
    }

    private void EditVisualButtonEvent(EditorDocument layout, int button)
    {
        if (!CommitVisualProperties(layout) || CurrentDesign(layout) is not { } design)
            return;

        if (layout.FilePath is not { } layoutPath || FindProjectRoot(Path.GetDirectoryName(layoutPath)!) is not { } root)
        {
            ShowDesignerError("Dogodek potrebuje vizualni projekt.", "Odpri ali shrani postavitev v projekt z datoteko arcticc.json.");
            return;
        }

        bool processWindow = design.Root.ProcessWindow;
        string entryPath = ProjectWorkspace.SourceFilePath(root);
        string codePath = processWindow
            ? ProjectWorkspace.ProcessSourcePath(layoutPath) : entryPath;
        try
        {
            VisualDesignNode node = design.GetNode(button);
            string? existingHandler = node.FileDialog == VisualFileDialog.SaveAs ? design.ManagedSaveHandler : node.Handler;
            if (existingHandler is null && node.OpenLayout is { } destination)
            {
                if (VisualMarkup.TryResolveApplicationLayoutPath(Path.GetDirectoryName(layoutPath)!, destination, out string? target))
                    OpenPath(target);
                else
                    ShowDesignerError("Ciljne postavitve ni bilo mogoče odpreti.", destination);
                return;
            }

            bool freestanding = ProjectManifest.Load(Path.Combine(root, ProjectManifest.ManifestFileName)).IsFreestanding;
            (string Path, string Source)? entry = null;
            if (freestanding && !processWindow)
            {
                string entrySource = ReadEventSource(entryPath);
                codePath = VisualEventSource.FreestandingSourcePath(layoutPath, entryPath, entrySource, existingHandler);
                if (codePath != entryPath)
                    entry = (entryPath, entrySource);
            }

            EditorDocument? code = FindOpenDocument(codePath);
            DiskDocumentContents? codeOnDisk = code is null ? ReadOptionalDiskDocument(codePath) : null;
            string codeSource = code?.Editor.Text ?? codeOnDisk?.Source ?? string.Empty;
            bool systemAction = freestanding && (design.Root.Role == VisualWidgetRole.Desktop || processWindow);
            bool documentOpen = freestanding && node.FileDialog == VisualFileDialog.Open;
            VisualEventEdit edit = VisualEventSource.Prepare(codeSource, codePath, existingHandler, design.Handlers, freestanding,
                systemAction, documentTabs: freestanding && !systemAction && design.HasDocumentTabs,
                documentSave: freestanding && !documentOpen && existingHandler is not null && existingHandler == design.ManagedSaveHandler,
                documentOpen: documentOpen, processWindow: processWindow, entry: entry,
                fieldNames: freestanding ? null : design.FieldNames);
            string updatedLayout = edit.Name == existingHandler ? layout.Editor.Text : design.BindButton(button, edit.Name);

            if (code is null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(codePath)!);
                code = AddDocument(codeSource, codePath, diskBaseline: codeOnDisk?.Stamp ?? DiskDocumentStamp.Missing);
            }
            code.Editor.ApplySourceEdit(edit.Source);
            layout.Editor.ApplySourceEdit(updatedLayout);
            RefreshVisualDesigner(layout);

            SelectDocumentTab(code);
            string text = code.Editor.Text;
            int position = PositionFromSpan(text, new SourceSpan(edit.Line, 1));
            while (position < text.Length && text[position] is ' ' or '\t')
                position++;
            code.Editor.Select(position, 0);
            code.Editor.ScrollToCaret();
            status.Text = $"Dogodek · {edit.Name}";
        }
        catch (LanguageException exception)
        {
            SourceSpan span = exception.Span;
            ShowDesignerError("Dogodka ni bilo mogoče pripraviti.",
                $"{span.FilePath ?? codePath}:{span.Line}:{span.Column} · {exception.Message}");
        }
        catch (Exception exception) when (IsFileError(exception) || exception is VisualMarkupException or ProjectManifestException)
        {
            ShowDesignerError("Dogodka ni bilo mogoče pripraviti.", exception.Message);
        }

        string ReadEventSource(string path) => FindOpenDocument(path)?.Editor.Text ??
            (File.Exists(path) ? File.ReadAllText(path) : string.Empty);
    }

    private void ShowDesignerError(string message, string details) => MessageBox.Show(this,
        $"{message}\n\n{details}", "Oblikovalnik", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private bool CommitVisualProperties(EditorDocument document)
    {
        if (document.VisualEditor is not { } visual || visual.Designer.CommitPendingProperties())
            return true;

        if (document != activeDocument && !IsDocumentLocked)
            SelectDocumentTab(document);
        return false;
    }
}
