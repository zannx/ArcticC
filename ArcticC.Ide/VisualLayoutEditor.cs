using System.ComponentModel;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed class VisualLayoutEditor : TableLayoutPanel
{
    private readonly Control sourcePane;
    private readonly SyntaxEditor sourceEditor;
    private readonly Button designerMode;
    private readonly Button sourceMode;
    private readonly IdeIconButton formAction;
    private readonly ToolTip actionTips = new() { InitialDelay = 700, ReshowDelay = 700 };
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
        designerMode = ModeButton(IdeIcon.Designer, "Oblikovalnik", 122, showLabel: true);
        sourceMode = ModeButton(IdeIcon.Xml, "XML", 84, showLabel: true);
        formAction = ModeButton(IdeIcon.ConvertToForm, "Pretvori v obrazec", 36);
        actionTips.SetToolTip(designerMode, "Odpri oblikovalnik postavitve");
        actionTips.SetToolTip(sourceMode, "Prikaži izvorni XML postavitve");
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

    internal bool ShowSource()
    {
        SelectMode(showDesigner: false);
        return !ShowingDesigner;
    }

    internal void FocusContents() => (ShowingDesigner ? (Control)designerMode : sourceEditor).Focus();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            actionTips.Dispose();
        base.Dispose(disposing);
    }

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
        bool toWindow = CurrentLayout?.Root.Kind == VisualWidgetKind.Form;
        string label = toWindow ? "Pretvori v okno" : "Pretvori v obrazec";
        formAction.Icon = toWindow ? IdeIcon.ConvertToWindow : IdeIcon.ConvertToForm;
        formAction.AccessibleName = label;
        actionTips.SetToolTip(formAction, label);
    }

    private static IdeIconButton ModeButton(IdeIcon icon, string label, int width, bool showLabel = false)
    {
        var button = new IdeIconButton(icon)
        {
            Text = showLabel ? label : string.Empty,
            AccessibleName = label,
            Size = new Size(width, 30),
            Margin = new Padding(0, 0, 6, 0),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = ProjectDialogStyle.Canvas,
            ForeColor = ProjectDialogStyle.Text,
        };
        button.FlatAppearance.BorderColor = ProjectDialogStyle.Selection;
        button.FlatAppearance.MouseOverBackColor = ProjectDialogStyle.Selection;
        return button;
    }
}
