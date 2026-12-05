using System.ComponentModel;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class VisualLayoutEditor : TableLayoutPanel
{
    private readonly Control sourcePane;
    private readonly SyntaxEditor sourceEditor;
    private readonly Button designerMode;
    private readonly Button sourceMode;
    private readonly Button formAction;
    private string? loadedPath;
    private bool terminalAvailable;
    private string? loadedTerminalLayoutPath;

    internal VisualLayoutEditor(Control sourcePane, SyntaxEditor sourceEditor)
    {
        this.sourcePane = sourcePane;
        this.sourceEditor = sourceEditor;
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        RowCount = 2;
        Margin = Padding.Empty;
        BackColor = ProjectDialogStyle.Canvas;
        RowStyles.Add(new(SizeType.Absolute, 37));
        RowStyles.Add(new(SizeType.Percent, 100));

        var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new(8, 3, 0, 3), WrapContents = false };
        designerMode = ModeButton("Oblikovalnik", 122);
        sourceMode = ModeButton("XML", 62);
        formAction = ModeButton("Pretvori v obrazec", 150);
        designerMode.Click += (_, _) => SelectMode(showDesigner: true);
        sourceMode.Click += (_, _) => SelectMode(showDesigner: false);
        formAction.Click += (_, _) => FormToggleRequested?.Invoke();
        tabs.Controls.Add(designerMode);
        tabs.Controls.Add(sourceMode);
        tabs.Controls.Add(formAction);
        Controls.Add(tabs, 0, 0);

        var content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        Designer.Dock = DockStyle.Fill;
        content.Controls.Add(sourcePane);
        content.Controls.Add(Designer);
        Controls.Add(content, 0, 1);
        SelectMode(showDesigner: true);
    }

    internal VisualDesignerControl Designer { get; } = new();
    internal VisualDesignerLayout? CurrentLayout { get; private set; }
    internal string? LoadedSource { get; private set; }
    internal bool ShowingDesigner { get; private set; }
    internal bool CanToggleForm => ShowingDesigner && CurrentLayout is { Root.Role: VisualWidgetRole.None } &&
        !string.Equals(Path.GetFileName(loadedPath), ProjectWorkspace.BootLayoutFileName, StringComparison.OrdinalIgnoreCase);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action? FormToggleRequested { get; set; }
    internal event Action? DesignerSelected;

    internal void RefreshSource(string source, string path, int? selectWidget = null, bool supportsTerminal = false,
        string? terminalLayoutPath = null)
    {
        if (LoadedSource == source && loadedPath == path && terminalAvailable == supportsTerminal &&
            loadedTerminalLayoutPath == terminalLayoutPath)
            return;

        LoadedSource = source;
        loadedPath = path;
        terminalAvailable = supportsTerminal;
        loadedTerminalLayoutPath = terminalLayoutPath;
        bool bootLayout = string.Equals(Path.GetFileName(path), ProjectWorkspace.BootLayoutFileName, StringComparison.OrdinalIgnoreCase);
        try
        {
            CurrentLayout = VisualDesignerLayout.Parse(source, path);
            Designer.ShowLayout(CurrentLayout, error: null, selectWidget, bootLayout,
                Path.IsPathFullyQualified(path) ? Path.GetDirectoryName(path) : null, supportsTerminal, terminalLayoutPath);
        }
        catch (VisualMarkupException exception)
        {
            CurrentLayout = null;
            Designer.ShowLayout(layout: null, exception.Message);
        }
        UpdateFormAction();
    }

    internal void FocusContents() => (ShowingDesigner ? (Control)designerMode : sourceEditor).Focus();

    private void SelectMode(bool showDesigner)
    {
        if (!showDesigner && ShowingDesigner && !Designer.CommitPendingProperties())
            return;

        ShowingDesigner = showDesigner;
        Designer.Visible = showDesigner;
        sourcePane.Visible = !showDesigner;
        designerMode.BackColor = showDesigner ? ProjectDialogStyle.Selection : ProjectDialogStyle.Canvas;
        sourceMode.BackColor = showDesigner ? ProjectDialogStyle.Canvas : ProjectDialogStyle.Selection;
        UpdateFormAction();
        if (showDesigner)
            DesignerSelected?.Invoke();
        else
            sourceEditor.Focus();
    }

    private void UpdateFormAction()
    {
        formAction.Visible = CanToggleForm;
        formAction.Text = CurrentLayout?.Root.Kind == VisualWidgetKind.Form ? "Pretvori v okno" : "Pretvori v obrazec";
    }

    private static Button ModeButton(string text, int width)
    {
        Button button = ProjectDialogStyle.Button(text, width: width);
        button.Dock = DockStyle.None;
        button.Height = 30;
        button.Margin = new Padding(0, 0, 6, 0);
        return button;
    }
}
