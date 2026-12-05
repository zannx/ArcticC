using System.Drawing.Drawing2D;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private readonly FlowLayoutPanel responsivePreview = new()
    {
        AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty,
        Padding = new Padding(12, 4, 8, 2), BackColor = ProjectDialogStyle.Surface,
    };
    private readonly CheckBox fitResponsivePreview = new()
    {
        AutoSize = true, Checked = true, Text = "Prilagodi oknu", ForeColor = ProjectDialogStyle.Text,
        Margin = new Padding(0, 3, 10, 3), AccessibleName = "Samodejna velikost predogleda",
    };
    private readonly ComboBox responsiveDevice = new()
    {
        AccessibleName = "Naprava predogleda", DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = ProjectDialogStyle.Canvas, ForeColor = ProjectDialogStyle.Text,
        Width = 172, Margin = new Padding(0, 2, 8, 2),
    };
    private readonly Button rotateResponsivePreview = ProjectDialogStyle.Button("Zasukaj", width: 76);
    private readonly NumericUpDown responsiveWidth = PreviewDimension("Širina predogleda (px)", 640);
    private readonly NumericUpDown responsiveHeight = PreviewDimension("Višina predogleda (px)", 480);
    private readonly List<ConstraintCanvas> constraintCanvases = [];
    private readonly Dictionary<int, CalculatedConstraintBounds> calculatedConstraintBounds = [];
    private Size customResponsiveSize = new(640, 480);
    private bool updatingResponsiveDimensions;

    private Control CreatePreviewViewport()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        host.ColumnStyles.Add(new(SizeType.Percent, 100));
        host.RowStyles.Add(new(SizeType.AutoSize));
        host.RowStyles.Add(new(SizeType.Percent, 100));
        responsiveDevice.Items.AddRange(
        [
            new PreviewDevice("Po meri", Size.Empty),
            new PreviewDevice("Telefon", new Size(360, 640)),
            new PreviewDevice("Tablica", new Size(768, 1024)),
            new PreviewDevice("Prenosnik", new Size(1280, 800)),
            new PreviewDevice("Namizje", new Size(1440, 900)),
        ]);
        responsiveDevice.SelectedIndex = 0;
        rotateResponsivePreview.AccessibleName = "Zasukaj predogled";
        rotateResponsivePreview.AccessibleDescription = "Zamenja širino in višino predogleda.";
        rotateResponsivePreview.Height = 25;
        rotateResponsivePreview.Margin = new Padding(0, 1, 8, 2);
        rotateResponsivePreview.Enabled = false;
        responsivePreview.Controls.Add(responsiveDevice);
        responsivePreview.Controls.Add(fitResponsivePreview);
        responsivePreview.Controls.Add(rotateResponsivePreview);
        AddDimension("Širina", responsiveWidth);
        AddDimension("Višina", responsiveHeight);
        responsivePreview.Visible = false;
        host.Controls.Add(responsivePreview, 0, 0);
        host.Controls.Add(viewport, 0, 1);
        fitResponsivePreview.CheckedChanged += (_, _) =>
        {
            responsiveWidth.Enabled = responsiveHeight.Enabled = rotateResponsivePreview.Enabled = !fitResponsivePreview.Checked;
            if (!updatingResponsiveDimensions)
                ResizePreviewPage();
        };
        responsiveDevice.SelectedIndexChanged += (_, _) =>
        {
            if (!updatingResponsiveDimensions && responsiveDevice.SelectedItem is PreviewDevice device)
                SetResponsiveDimensions(device.Size.IsEmpty ? customResponsiveSize : device.Size);
        };
        rotateResponsivePreview.Click += (_, _) =>
        {
            Size current = ResponsiveDimensions;
            SetResponsiveDimensions(new Size(current.Height, current.Width));
        };
        responsiveWidth.ValueChanged += ResponsiveDimensionChanged;
        responsiveHeight.ValueChanged += ResponsiveDimensionChanged;
        return host;

        void AddDimension(string name, NumericUpDown dimension)
        {
            var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 8, 0) };
            group.Controls.Add(new Label
            {
                AutoSize = true, Text = name, ForeColor = ProjectDialogStyle.Text, Margin = new Padding(0, 5, 5, 0),
            });
            group.Controls.Add(dimension);
            responsivePreview.Controls.Add(group);
        }
    }

    private Size ResponsiveDimensions => new((int)responsiveWidth.Value, (int)responsiveHeight.Value);

    private void SetResponsiveDimensions(Size size)
    {
        updatingResponsiveDimensions = true;
        try
        {
            fitResponsivePreview.Checked = false;
            responsiveWidth.Value = size.Width;
            responsiveHeight.Value = size.Height;
            if (responsiveDevice.SelectedIndex == 0)
                customResponsiveSize = size;
        }
        finally { updatingResponsiveDimensions = false; }
        ResizePreviewPage();
    }

    private void ResponsiveDimensionChanged(object? sender, EventArgs args)
    {
        if (updatingResponsiveDimensions)
            return;
        customResponsiveSize = ResponsiveDimensions;
        updatingResponsiveDimensions = true;
        try { responsiveDevice.SelectedIndex = 0; }
        finally { updatingResponsiveDimensions = false; }
        ResizePreviewPage();
    }

    private static NumericUpDown PreviewDimension(string name, int value) => new()
    {
        AccessibleName = name, Minimum = 120, Maximum = VisualMarkup.MaxWidgetSize, Value = value,
        Width = 64, Enabled = false, BackColor = ProjectDialogStyle.Canvas, ForeColor = ProjectDialogStyle.Text,
        Margin = new Padding(0, 2, 0, 2),
    };

    private static bool ContainsConstraints(VisualDesignNode node) => node.ConstraintLayout is not null ||
        node.Children.Any(ContainsConstraints);

    private void ConstraintVisibilityChanged(object? sender, EventArgs args)
    {
        if (Visible && constraintLinks.Count != 0)
            RefreshConstraintLinks();
    }

    private int ConstraintPreviewHeight(bool simulated)
    {
        int offered = simulated ? Scale((int)responsiveHeight.Value) : viewport.ClientSize.Height;
        if (root?.Height is int height)
            offered = Math.Min(offered, Scale(height));
        return Math.Max(Scale(36), offered - Scale(64));
    }

    private void ResizeConstraintCanvases(bool simulated)
    {
        int offeredHeight = ConstraintPreviewHeight(simulated);
        foreach (ConstraintCanvas canvas in constraintCanvases)
        {
            int height = canvas.Node.Height is int authored ? Math.Min(Scale(authored), offeredHeight) : offeredHeight;
            if (!canvas.Host.IsDisposed && canvas.Host.Height != height)
                canvas.Host.Height = height;
        }
    }

    private Control BuildConstraintPreview(VisualDesignNode node, PreviewText text)
    {
        var host = new Panel { Dock = DockStyle.Top, Margin = Padding.Empty, Height = Scale(node.Height ?? 240) };
        var canvas = new Panel
        {
            AccessibleName = "Platno ConstraintLayout", BackColor = PreviewColor(node.Background, PreviewGroup), Margin = Padding.Empty,
        };
        host.Controls.Add(canvas);
        if (node.Constraints is null)
            constraintCanvases.Add(new(node, host));

        var slots = new ConstraintSlot[node.Children.Count];
        var append = new DropGap(node.Id, node.Children.Count, horizontal: false) { Visible = false };
        canvas.Controls.Add(append);
        RegisterDropTarget(canvas, _ => append);
        RegisterDropTarget(host, _ => append);
        RegisterWidgetSelection(node, canvas, host);
        RoundPreview(canvas, node.CornerRadius);

        for (int index = 0; index < slots.Length; index++)
        {
            VisualDesignNode child = node.Children[index];
            Control widget = child.ConstraintChain is not null ? new Panel() :
                ConstraintHelperOrientation(child) is bool guide ? BuildConstraintGuide(child, guide) : BuildWidget(child, text);
            Size preferred = PrepareConstrainedWidget(child, widget);
            canvas.Controls.Add(widget);
            widget.BringToFront();
            if (child.Kind is not (VisualWidgetKind.ConstraintLayout or VisualWidgetKind.StackPanel))
            {
                RegisterDropTarget(widget, _ => append);
                foreach (Control surface in widget.Controls)
                    RegisterDropTarget(surface, _ => append);
            }
            slots[index] = new(child, widget, preferred);
        }
        var byId = slots.ToDictionary(slot => slot.Node.Id);
        ConstraintLinkPreview links = AttachConstraintLinks(canvas, slots);

        host.SizeChanged += (_, _) => Arrange();
        host.LocationChanged += (_, _) => InspectCanvas();
        host.DpiChangedAfterParent += (_, _) => Arrange();
        Arrange();
        return host;

        void Arrange()
        {
            int width = node.Width is int authored ? Math.Min(Scale(authored), host.ClientSize.Width) : host.ClientSize.Width;
            int height = host.ClientSize.Height;
            canvas.Bounds = new Rectangle(0, 0, width, height);
            if (node.ConstraintLayout is not { } constraints || width <= 0 || height <= 0)
            {
                if (node.Constraints is null)
                    calculatedConstraintBounds.Remove(node.Id);
                foreach (ConstraintSlot slot in slots)
                    calculatedConstraintBounds.Remove(slot.Node.Id);
                RefreshConstraintInspector();
                return;
            }

            var extent = new VisualConstraintSize(LogicalSize(width), LogicalSize(height));
            VisualConstraintRectangle[] positions = constraints.Arrange(extent.Width, extent.Height, Measure);
            canvas.SuspendLayout();
            try
            {
                for (int index = 0; index < positions.Length; index++)
                {
                    ConstraintSlot slot = slots[index];
                    VisualConstraintRectangle box = positions[index];
                    if (slot.Node.ConstraintChain is null)
                        calculatedConstraintBounds[slot.Node.Id] = new(box, extent);
                    Rectangle bounds = ConstraintHelperOrientation(slot.Node) is bool guide
                        ? GuideBounds(guide, box, canvas.ClientSize) :
                          Rectangle.FromLTRB(Scale(box.X), Scale(box.Y), Scale(box.X + box.Width), Scale(box.Y + box.Height));
                    slot.Control.Bounds = bounds;
                    slot.Control.Visible = slot.Node.ConstraintChain is null && bounds.Width > 0 && bounds.Height > 0;
                }
            }
            finally { canvas.ResumeLayout(); }
            PositionConstraintLinks(links);
            InspectCanvas();
        }

        void InspectCanvas()
        {
            if (node.Constraints is null && canvas.Width > 0 && canvas.Height > 0)
            {
                var bounds = new VisualConstraintRectangle(LogicalSize(host.Left), LogicalSize(host.Top),
                    LogicalSize(canvas.Width), LogicalSize(canvas.Height));
                calculatedConstraintBounds[node.Id] = new(bounds, ParentSize: null);
            }
            RefreshConstraintInspector();
        }

        VisualConstraintSize Measure(VisualDesignNode child, int? width)
        {
            ConstraintSlot slot = byId[child.Id];
            Size preferred = width is int available && child.Kind is (VisualWidgetKind.TextBlock or VisualWidgetKind.StackPanel)
                ? slot.Control.GetPreferredSize(new Size(Math.Max(1, Scale(available)), 0)) : slot.Preferred;
            return new(LogicalSize(preferred.Width), LogicalSize(preferred.Height));
        }
    }

    private void RefreshConstraintInspector()
    {
        if (selectedWidget is { } selected && calculatedConstraintBounds.TryGetValue(selected.Id, out CalculatedConstraintBounds measured))
            properties.ShowCalculatedBounds(measured.Rectangle, displayedLayout?.GetParent(selected.Id), measured.ParentSize);
        else
            properties.ShowCalculatedBounds(null);
    }

    private static Size PrepareConstrainedWidget(VisualDesignNode node, Control widget)
    {
        Size preferred = widget.GetPreferredSize(Size.Empty);
        widget.Dock = DockStyle.None;
        widget.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        widget.AutoSize = false;
        widget.MinimumSize = widget.MaximumSize = Size.Empty;
        widget.Margin = Padding.Empty;
        if (widget is TableLayoutPanel panel && node.Kind == VisualWidgetKind.Button && panel.Controls[0] is Button button)
        {
            preferred = button.GetPreferredSize(Size.Empty);
            button.AutoSize = false;
            button.MinimumSize = button.MaximumSize = Size.Empty;
            button.Dock = DockStyle.Fill;
            panel.RowStyles[0] = new RowStyle(SizeType.Percent, 100);
        }
        else if (widget is TableLayoutPanel field && node.Kind == VisualWidgetKind.TextBox && field.Controls[1] is TextBox input)
        {
            input.AutoSize = false;
            input.MinimumSize = input.MaximumSize = Size.Empty;
            input.Dock = DockStyle.Fill;
            field.RowStyles[1] = new RowStyle(SizeType.Percent, 100);
        }
        return preferred;
    }

    private static bool? ConstraintHelperOrientation(VisualDesignNode node) =>
        node.ConstraintGuide?.PlacesHorizontalCoordinate ?? node.ConstraintBarrier?.PlacesHorizontalCoordinate;

    private Control BuildConstraintGuide(VisualDesignNode node, bool vertical)
    {
        var line = new Panel { AccessibleName = $"Vodilo {node.Constraints?.LayoutId}", Margin = Padding.Empty };
        RegisterWidgetSelection(node, line);
        line.Paint += (_, args) =>
        {
            using var pen = new Pen(selectedWidget?.Id == node.Id ? SelectionOutline : QuietInk) { DashStyle = DashStyle.Dash };
            if (vertical)
                args.Graphics.DrawLine(pen, line.Width / 2, 0, line.Width / 2, line.Height);
            else
                args.Graphics.DrawLine(pen, 0, line.Height / 2, line.Width, line.Height / 2);
        };
        return line;
    }

    private Rectangle GuideBounds(bool vertical, VisualConstraintRectangle box, Size canvas)
    {
        int width = Math.Max(1, Scale(3));
        return vertical
            ? new(RectanglePosition(box.X, canvas.Width), 0, width, canvas.Height)
            : new(0, RectanglePosition(box.Y, canvas.Height), canvas.Width, width);

        int RectanglePosition(int offset, int extent) => Math.Clamp(Scale(offset) - width / 2, 0, Math.Max(0, extent - width));
    }

    private int LogicalSize(int devicePixels) => (int)Math.Round(devicePixels * 96d / DeviceDpi);

    private sealed record ConstraintCanvas(VisualDesignNode Node, Control Host);
    private sealed record ConstraintSlot(VisualDesignNode Node, Control Control, Size Preferred);
    private readonly record struct CalculatedConstraintBounds(VisualConstraintRectangle Rectangle, VisualConstraintSize? ParentSize);
    private sealed record PreviewDevice(string Name, Size Size)
    {
        public override string ToString() => Size.IsEmpty ? Name : $"{Name} · {Size.Width} × {Size.Height}";
    }
}
