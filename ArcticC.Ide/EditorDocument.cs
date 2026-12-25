using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class EditorDocument
{
    private string _untitledName;
    private string? filePath;
    private readonly Panel sourcePane;

    internal EditorDocument(string source, string? filePath, string untitledName, bool initial = false,
        bool forceVisualLayout = false)
    {
        _untitledName = untitledName;
        this.filePath = filePath;
        IsInitial = initial;
        Newline = GetNewline(source, filePath);

        Editor = new SyntaxEditor
        {
            Dock = DockStyle.Fill,
            AccessibleName = "Izvorna koda ArcticC",
            Text = source,
        };
        Editor.Select(0, 0);
        Editor.ClearUndo();
        Gutter = new LineNumberGutter(Editor) { Dock = DockStyle.Left };
        Gutter.SetDebugLines(Breakpoints, null);

        sourcePane = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Editor.BackColor,
            Padding = new Padding(0, 9, 6, 6),
        };
        var textPane = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Editor.BackColor,
            Padding = new Padding(8, 0, 0, 0),
        };
        textPane.Controls.Add(Editor);
        sourcePane.Controls.Add(textPane);
        sourcePane.Controls.Add(Gutter);

        Page = new TabPage { BackColor = Editor.BackColor, Tag = this };
        Page.Controls.Add(sourcePane);
        UpdateEditorMode(forceVisualLayout);
        UpdateCaption();
    }

    internal string? FilePath
    {
        get => filePath;
        set
        {
            filePath = value;
            UpdateEditorMode();
        }
    }
    internal bool IsVisualLayout => VisualEditor is not null;
    internal VisualLayoutEditor? VisualEditor { get; private set; }
    internal event Action<int, int, VisualWidgetKind, bool>? WidgetDropped;
    internal event Action<int[], VisualSelectionCommand>? SelectionEditRequested;
    internal event Action<int>? ButtonActivated;
    internal event Action<int, VisualWidgetProperty, string?>? WidgetPropertyChanged;
    internal event Func<int, VisualWallpaperLayer?, bool>? WallpaperLayerChanged;
    internal event Action? DesignerSelected;
    internal bool IsDirty { get; set; }
    internal bool IsInitial { get; }
    internal string Newline { get; private set; }
    internal void SetSavedNewline(string newline) => Newline = newline;
    internal string DisplayName => FilePath is { } path ? Path.GetFileName(path) : _untitledName;
    internal SyntaxEditor Editor { get; }
    internal LineNumberGutter Gutter { get; }
    internal TabPage Page { get; }
    internal HashSet<int> Breakpoints { get; } = [];
    internal string[]? BreakpointSourceLines { get; set; }

    internal void FocusContents()
    {
        if (VisualEditor is { } visual)
            visual.FocusContents();
        else
            Editor.Focus();
    }

    private void UpdateEditorMode(bool forceVisualLayout = false)
    {
        // Unsaved copies of a layout keep their designer and save as .arcticui files.
        bool showVisualEditor = filePath is null ? forceVisualLayout || VisualEditor is not null :
            string.Equals(Path.GetExtension(filePath), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase);
        Editor.SetMarkupMode(showVisualEditor);
        if (showVisualEditor && VisualEditor is null)
        {
            var visual = new VisualLayoutEditor(sourcePane, Editor);
            visual.Designer.WidgetDropped += (container, index, kind, documentPath) =>
                WidgetDropped?.Invoke(container, index, kind, documentPath);
            visual.Designer.SelectionEditRequested += (ids, command) => SelectionEditRequested?.Invoke(ids, command);
            visual.Designer.ButtonActivated += button => ButtonActivated?.Invoke(button);
            visual.Designer.PropertyChanged += (id, property, value) => WidgetPropertyChanged?.Invoke(id, property, value);
            visual.Designer.WallpaperLayerChanged += (index, layer) => WallpaperLayerChanged?.Invoke(index, layer) == true;
            visual.DesignerSelected += () => DesignerSelected?.Invoke();
            VisualEditor = visual;
            Page.Controls.Add(visual);
        }
        else if (!showVisualEditor && VisualEditor is { } old)
        {
            Page.Controls.Add(sourcePane);
            sourcePane.Show();
            VisualEditor = null;
            old.Dispose();
        }
    }

    internal void DetachFromFile()
    {
        _untitledName = $"{DisplayName} (kopija)";
        FilePath = null;
        IsDirty = true;
    }

    internal void UpdateCaption()
    {
        Page.Text = IsDirty ? $"{DisplayName} *" : DisplayName;
        Page.ToolTipText = FilePath ?? _untitledName;
    }

    internal void AdoptLineEndings(string source) => Newline = GetNewline(source, FilePath);

    private static string GetNewline(string source, string? filePath)
    {
        int firstNewline = source.AsSpan().IndexOfAny('\r', '\n');
        if (filePath is null || firstNewline < 0)
            return Environment.NewLine;
        if (source[firstNewline] == '\n')
            return "\n";

        return firstNewline + 1 < source.Length && source[firstNewline + 1] == '\n' ? "\r\n" : "\r";
    }
}
