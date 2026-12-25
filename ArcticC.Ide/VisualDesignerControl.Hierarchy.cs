using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private readonly TreeView hierarchy = new()
    {
        AccessibleName = "Drevo gradnikov",
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        LineColor = ProjectDialogStyle.Muted,
        BorderStyle = BorderStyle.None,
        HideSelection = false,
        ShowNodeToolTips = true,
    };
    private readonly Dictionary<int, TreeNode> hierarchyNodes = [];
    private HierarchyLocation[] selectionLocation = [];
    private int hierarchySelectionRequest;
    private bool synchronizingHierarchy;

    private Control CreateDesignerSidebar()
    {
        var sidebar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ColumnCount = 1,
            RowCount = 2,
        };
        sidebar.ColumnStyles.Add(new(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new(SizeType.Percent, 52));
        sidebar.RowStyles.Add(new(SizeType.Percent, 48));
        sidebar.Controls.Add(CreateToolbox(), 0, 0);

        var outline = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 0),
            Padding = new Padding(8, 8, 8, 6),
            BackColor = ProjectDialogStyle.Surface,
            ColumnCount = 1,
            RowCount = 3,
        };
        outline.ColumnStyles.Add(new(SizeType.Percent, 100));
        outline.RowStyles.Add(new(SizeType.Absolute, 27));
        outline.RowStyles.Add(new(SizeType.Percent, 100));
        outline.RowStyles.Add(new(SizeType.Absolute, 32));

        var caption = MakeText("Drevo gradnikov", ProjectDialogStyle.Text);
        SetHeadingFont(caption, 11);
        outline.Controls.Add(caption, 0, 0);

        hierarchy.ItemHeight = Scale(23);
        hierarchy.Indent = Scale(14);
        hierarchy.DpiChangedAfterParent += (_, _) =>
        {
            hierarchy.ItemHeight = Scale(23);
            hierarchy.Indent = Scale(14);
        };
        hierarchy.BeforeSelect += HierarchyBeforeSelect;
        outline.Controls.Add(hierarchy, 0, 1);
        outline.Controls.Add(CreateSelectionActions(), 0, 2);
        sidebar.Controls.Add(outline, 0, 1);
        return sidebar;
    }

    private VisualDesignNode? RefreshWidgetHierarchy(VisualDesignNode? model, int? explicitSelection)
    {
        hierarchySelectionRequest++;
        synchronizingHierarchy = true;
        hierarchy.BeginUpdate();
        try
        {
            hierarchyNodes.Clear();
            if (model is null)
            {
                hierarchy.Nodes.Clear();
                return null;
            }

            if (hierarchy.Nodes.Count == 1 && HierarchyShapeMatches(hierarchy.Nodes[0], model))
            {
                RefreshHierarchyNode(hierarchy.Nodes[0], model);
            }
            else
            {
                hierarchy.Nodes.Clear();
                TreeNode newRoot = AddHierarchyNode(hierarchy.Nodes, model);
                if (hierarchyNodes.Count <= 30)
                    newRoot.ExpandAll();
                else
                    newRoot.Expand();
            }

            if (explicitSelection is int id && hierarchyNodes.TryGetValue(id, out TreeNode? requested))
                return (VisualDesignNode)requested.Tag!;

            return ResolveHierarchyLocation();
        }
        finally
        {
            hierarchy.EndUpdate();
            synchronizingHierarchy = false;
        }
    }

    private static bool HierarchyShapeMatches(TreeNode node, VisualDesignNode model)
    {
        if (node.Tag is not VisualDesignNode existing || existing.Kind != model.Kind ||
            existing.Role != model.Role || node.Nodes.Count != model.Children.Count)
            return false;

        for (int index = 0; index < model.Children.Count; index++)
        {
            if (!HierarchyShapeMatches(node.Nodes[index], model.Children[index]))
                return false;
        }
        return true;
    }

    private void RefreshHierarchyNode(TreeNode node, VisualDesignNode model)
    {
        ApplyHierarchyLabel(node, model);
        for (int index = 0; index < model.Children.Count; index++)
            RefreshHierarchyNode(node.Nodes[index], model.Children[index]);
    }

    private TreeNode AddHierarchyNode(TreeNodeCollection parent, VisualDesignNode model)
    {
        var node = new TreeNode();
        ApplyHierarchyLabel(node, model);
        parent.Add(node);
        foreach (VisualDesignNode child in model.Children)
            AddHierarchyNode(node.Nodes, child);
        return node;
    }

    private void ApplyHierarchyLabel(TreeNode node, VisualDesignNode model)
    {
        string kind = model.Role switch
        {
            VisualWidgetRole.Desktop => "Namizje",
            VisualWidgetRole.Taskbar => "Opravilna vrstica",
            VisualWidgetRole.StartMenu => "Meni Start",
            VisualWidgetRole.Start => "Gumb Start",
            VisualWidgetRole.Settings => "Gumb za nastavitve",
            _ when model.Terminal => "Terminal",
            _ when model.ProcessWindow => "Okno procesa",
            _ => model.Kind.ToString(),
        };
        string caption = HierarchyCaption(model).ReplaceLineEndings(" ").Replace('\t', ' ').Trim();
        if (caption.Length > 90)
            caption = caption[..89] + "…";
        string label = string.IsNullOrEmpty(caption) || caption == kind ? kind : $"{kind} · {caption}";
        if (model.Constraints?.LayoutId is { } layoutId)
            label += $" · {layoutId}";
        if (model.Field is { } key && key != caption)
            label += $" · {key}";
        if (node.Text != label)
            node.Text = label;
        node.ToolTipText = label;
        node.Tag = model;
        hierarchyNodes.Add(model.Id, node);
    }

    private void HierarchyBeforeSelect(object? sender, TreeViewCancelEventArgs args)
    {
        if (synchronizingHierarchy || args.Node?.Tag is not VisualDesignNode requested)
            return;

        // A successful property commit may rebuild the layout. Leave the native selection callback first.
        args.Cancel = true;
        bool extend = ModifierKeys.HasFlag(Keys.Control);
        int revision = ++hierarchySelectionRequest;
        BeginInvoke((Action)(() =>
        {
            if (IsDisposed || Disposing || revision != hierarchySelectionRequest ||
                !CommitPendingProperties() || !hierarchyNodes.TryGetValue(requested.Id, out TreeNode? current) ||
                current.Tag is not VisualDesignNode widget)
                return;

            SelectWidget(widget, extend);
            if (selectionSurfaces.TryGetValue(widget.Id, out Control? preview) && preview.Visible)
                viewport.ScrollControlIntoView(preview);
        }));
    }

    private void SynchronizeHierarchySelection(VisualDesignNode? widget)
    {
        hierarchySelectionRequest++;
        TreeNode? node = widget is not null ? hierarchyNodes.GetValueOrDefault(widget.Id) : null;
        if (node is not null)
            selectionLocation = SaveHierarchyLocation(node);

        synchronizingHierarchy = true;
        try
        {
            if (hierarchy.SelectedNode != node)
            {
                hierarchy.SelectedNode = node;
                node?.EnsureVisible();
            }
        }
        finally
        {
            synchronizingHierarchy = false;
        }
    }

    private static string HierarchyIdentity(VisualDesignNode model) => model.Constraints?.LayoutId ?? model.Field ?? HierarchyCaption(model);

    private static string HierarchyCaption(VisualDesignNode model) =>
        string.IsNullOrWhiteSpace(model.Text) ? model.Placeholder ?? string.Empty : model.Text;

    private HierarchyLocation[] SaveHierarchyLocation(TreeNode node)
    {
        var result = new Stack<HierarchyLocation>();
        for (TreeNode? current = node; current is not null; current = current.Parent)
        {
            var model = (VisualDesignNode)current.Tag!;
            TreeNodeCollection branch = current.Parent?.Nodes ?? hierarchy.Nodes;
            int peerCount = branch.Cast<TreeNode>().Count(candidate =>
                candidate.Tag is VisualDesignNode peer && peer.Kind == model.Kind && peer.Role == model.Role);
            result.Push(new(model.Kind, model.Role, HierarchyIdentity(model), current.Index, peerCount));
        }
        return result.ToArray();
    }

    private VisualDesignNode? ResolveHierarchyLocation()
    {
        TreeNodeCollection branch = hierarchy.Nodes;
        TreeNode? found = null;
        foreach (HierarchyLocation part in selectionLocation)
        {
            TreeNode[] peers = branch.Cast<TreeNode>().Where(part.MatchesKind).ToArray();
            TreeNode[] exact = peers.Where(part.MatchesCaption).ToArray();
            if (exact.Length == 1)
            {
                found = exact[0];
            }
            else if (part.Index < branch.Count && peers.Length == part.PeerCount && part.MatchesKind(branch[part.Index]))
            {
                found = branch[part.Index];
            }
            else
            {
                return null;
            }

            branch = found.Nodes;
        }
        return found?.Tag as VisualDesignNode;
    }

    private readonly record struct HierarchyLocation(VisualWidgetKind Kind, VisualWidgetRole Role, string Caption, int Index, int PeerCount)
    {
        internal bool MatchesKind(TreeNode node) => node.Tag is VisualDesignNode model && model.Kind == Kind && model.Role == Role;

        internal bool MatchesCaption(TreeNode node) => node.Tag is VisualDesignNode model && HierarchyIdentity(model) == Caption;
    }
}
