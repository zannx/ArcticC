using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private readonly HashSet<int> selectionIds = [];
    private readonly ContextMenuStrip selectionMenu = new() { ShowImageMargin = false };
    private readonly Button selectionActions = new()
    {
        Dock = DockStyle.Fill,
        AccessibleName = "Uredi izbor gradnikov",
        AccessibleDescription = "Za več gradnikov drži Ctrl in klikni gradnike v isti skupini.",
        FlatStyle = FlatStyle.Flat,
        BackColor = ProjectDialogStyle.Canvas,
        ForeColor = ProjectDialogStyle.Text,
        Margin = new(0, 3, 0, 0),
    };

    internal event Action<int[], VisualSelectionCommand>? SelectionEditRequested;

    private Button CreateSelectionActions()
    {
        selectionActions.FlatAppearance.BorderColor = ProjectDialogStyle.Selection;
        selectionActions.Click += (_, _) => selectionMenu.Show(selectionActions, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        selectionMenu.Items.Add(new ToolStripMenuItem("Več gradnikov s Ctrl + klik") { Enabled = false });
        var selectAll = new ToolStripMenuItem("Izberi vse v skupini") { ShortcutKeyDisplayString = "Ctrl+A" };
        selectAll.Click += (_, _) => SelectSiblings();
        selectionMenu.Items.Add(selectAll);
        selectionMenu.Items.Add(new ToolStripSeparator());
        Add("Premakni navzgor", VisualSelectionCommand.MoveUp, "Alt+↑");
        Add("Premakni navzdol", VisualSelectionCommand.MoveDown, "Alt+↓");
        Add("Podvoji", VisualSelectionCommand.Duplicate, "Ctrl+D");
        Add("Združi v vrstico", VisualSelectionCommand.GroupHorizontal, "Ctrl+G");
        Add("Združi v stolpec", VisualSelectionCommand.GroupVertical, "Ctrl+Shift+G");
        Add("Razdruži", VisualSelectionCommand.Ungroup);
        selectionMenu.Items.Add(new ToolStripSeparator());
        Add("Poravnaj levo", VisualSelectionCommand.AlignLeft);
        Add("Poravnaj desno", VisualSelectionCommand.AlignRight);
        Add("Poravnaj zgoraj", VisualSelectionCommand.AlignTop);
        Add("Poravnaj spodaj", VisualSelectionCommand.AlignBottom);
        Add("Razporedi vodoravno", VisualSelectionCommand.DistributeHorizontal);
        Add("Razporedi navpično", VisualSelectionCommand.DistributeVertical);
        selectionMenu.Items.Add(new ToolStripSeparator());
        Add("Odstrani", VisualSelectionCommand.Delete, "Del");
        selectionMenu.Opening += (_, _) =>
        {
            var commands = displayedLayout?.SelectionCommands(selectionIds).ToHashSet();
            foreach (ToolStripItem item in selectionMenu.Items)
                if (item.Tag is VisualSelectionCommand command)
                    item.Enabled = commands?.Contains(command) == true;
        };

        // TreeView emits BeforeSelect only when its focused row changes.
        hierarchy.MouseDown += (_, args) =>
        {
            if (hierarchy.GetNodeAt(args.Location)?.Tag is not VisualDesignNode node)
                return;
            bool right = args.Button == MouseButtons.Right;
            bool extend = !right && ModifierKeys.HasFlag(Keys.Control);
            if (!right && (args.Button != MouseButtons.Left || selectedWidget?.Id != node.Id || selectionIds.Count <= 1))
                return;
            Point location = hierarchy.PointToScreen(args.Location);
            int revision = ++hierarchySelectionRequest;
            BeginInvoke((Action)(() =>
            {
                if (IsDisposed || Disposing || revision != hierarchySelectionRequest ||
                    !CommitPendingProperties() || displayedLayout is not { } current)
                    return;
                if (!(right && selectionIds.Contains(node.Id)))
                    SelectWidget(current.GetNode(node.Id), extend);
                if (right && selectionActions.Enabled)
                    selectionMenu.Show(location);
            }));
        };
        return selectionActions;

        void Add(string caption, VisualSelectionCommand command, string shortcut = "")
        {
            var item = new ToolStripMenuItem(caption) { Tag = command, ShortcutKeyDisplayString = shortcut };
            item.Click += (_, _) => RequestSelectionEdit(command);
            selectionMenu.Items.Add(item);
        }
    }

    private VisualDesignNode? UpdateSelection(VisualDesignNode? widget, bool extend, int[]? restore)
    {
        int[] previous = [.. selectionIds];
        if (restore is not null)
        {
            selectionIds.Clear();
            selectionIds.UnionWith(restore);
        }
        else if (extend && displayedLayout is { } design && widget is not null && selectedWidget is not null &&
            design.GetParent(widget.Id) is { } parent && ReferenceEquals(design.GetParent(selectedWidget.Id), parent))
        {
            if (!selectionIds.Add(widget.Id) && selectionIds.Count > 1)
            {
                selectionIds.Remove(widget.Id);
                widget = selectionIds.Contains(selectedWidget.Id) ? selectedWidget : design.GetNode(selectionIds.Min());
            }
        }
        else
        {
            selectionIds.Clear();
            if (widget is not null)
                selectionIds.Add(widget.Id);
        }

        foreach (int id in previous.Union(selectionIds))
        {
            if (hierarchyNodes.TryGetValue(id, out TreeNode? entry))
                entry.BackColor = selectionIds.Contains(id) ? ProjectDialogStyle.Selection : Color.Empty;
            if (selectionSurfaces.TryGetValue(id, out Control? preview))
                preview.Invalidate();
        }

        selectionActions.Enabled = displayedLayout?.SelectionCommands(selectionIds).Any() == true;
        selectionActions.Text = selectionActions.Enabled ? $"Uredi izbor ({selectionIds.Count}) ▴" : "Izbor s Ctrl + klik";
        return widget;
    }

    internal void RestoreSelection(int[] selection)
    {
        if (displayedLayout is not { } design)
            return;
        SelectWidget(design.GetNode(selection[0]), restore: selection);
        if (selectionSurfaces.TryGetValue(selection[0], out Control? preview) && preview.Visible)
            viewport.ScrollControlIntoView(preview);
        hierarchy.Focus();
    }

    private void RequestSelectionEdit(VisualSelectionCommand command)
    {
        if (displayedLayout?.SelectionCommands(selectionIds).Contains(command) == true)
            SelectionEditRequested?.Invoke([.. selectionIds], command);
    }

    private void SelectSiblings()
    {
        if (!CommitPendingProperties() || selectedWidget is not { } widget ||
            displayedLayout?.GetParent(widget.Id) is not { } group)
            return;

        int[] ids = group.Children.Where(child => child.Kind is not
            (VisualWidgetKind.Guideline or VisualWidgetKind.Barrier or VisualWidgetKind.Chain))
            .Select(child => child.Id).ToArray();
        if (ids.Length > 0)
            RestoreSelection(ids);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (selectionActions.Enabled && (hierarchy.ContainsFocus || viewport.ContainsFocus || selectionActions.Focused))
        {
            if (keyData == (Keys.Control | Keys.A))
            {
                SelectSiblings();
                return true;
            }
            VisualSelectionCommand? command = keyData switch
            {
                Keys.Control | Keys.D => VisualSelectionCommand.Duplicate,
                Keys.Control | Keys.G => VisualSelectionCommand.GroupHorizontal,
                Keys.Control | Keys.Shift | Keys.G => VisualSelectionCommand.GroupVertical,
                Keys.Alt | Keys.Up => VisualSelectionCommand.MoveUp,
                Keys.Alt | Keys.Down => VisualSelectionCommand.MoveDown,
                Keys.Delete => VisualSelectionCommand.Delete,
                _ => null,
            };
            if (command.HasValue)
            {
                RequestSelectionEdit(command.Value);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
