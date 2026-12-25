using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl : UserControl
{
    private const string DragFormat = "ArcticC.Ide.VisualDesigner.Widget";
    private static readonly Color PreviewBackground = Color.FromArgb(229, 239, 239);
    private static readonly Color PreviewGroup = Color.FromArgb(242, 248, 248);
    private static readonly Color Ink = Color.FromArgb(23, 36, 51);
    private static readonly Color QuietInk = Color.FromArgb(74, 105, 110);
    private static readonly Color PreviewAccent = Color.FromArgb(20, 85, 78);
    private static readonly Color SelectionOutline = Color.FromArgb(34, 111, 201);
    private static readonly Color FormHeader = Color.FromArgb(32, 57, 76);
    private static readonly Color FormButton = Color.FromArgb(41, 73, 95);
    private static readonly Color FormClose = Color.FromArgb(135, 60, 69);
    private static readonly Color FormInk = Color.FromArgb(241, 246, 252);
    private static readonly ToolEntry[] Tools =
    [
        new(VisualWidgetKind.StackPanel, "StackPanel"),
        new(VisualWidgetKind.ConstraintLayout, "ConstraintLayout"),
        new(VisualWidgetKind.Guideline, "Vodilo"),
        new(VisualWidgetKind.TextBlock, "TextBlock"),
        new(VisualWidgetKind.TextBox, "TextBox"),
        new(VisualWidgetKind.TextBox, "Poimenovano polje", NamedField: true),
        new(VisualWidgetKind.TabStrip, "Zavihki"),
        new(VisualWidgetKind.TextBox, "Pot dokumenta", DocumentPath: true),
        new(VisualWidgetKind.Button, "Button"),
        new(VisualWidgetKind.PixelCanvas, "Platno"),
        new(VisualWidgetKind.InstalledApps, "Nameščene aplikacije"),
        new(VisualWidgetKind.FileExplorer, "Raziskovalec datotek"),
        new(VisualWidgetKind.Clock, "Ura"),
        new(VisualWidgetKind.Calendar, "Koledar"),
    ];

    private readonly ListBox toolbox = new()
    {
        AccessibleName = "Gradniki",
        Dock = DockStyle.Fill,
        BackColor = ProjectDialogStyle.Surface,
        ForeColor = ProjectDialogStyle.Text,
        BorderStyle = BorderStyle.None,
        DrawMode = DrawMode.OwnerDrawFixed,
        IntegralHeight = false,
        Margin = Padding.Empty,
    };

    private readonly Panel viewport = new()
    {
        AccessibleName = "Predogled postavitve",
        Dock = DockStyle.Fill,
        AutoScroll = true,
        BackColor = PreviewBackground,
        Margin = Padding.Empty,
    };

    private readonly TableLayoutPanel previewPage = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 3,
        RowCount = 1,
        Margin = Padding.Empty,
    };
    private readonly ColumnStyle previewWidth = new(SizeType.Absolute, 624);
    private readonly TableLayoutPanel layout = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 2 };
    private readonly VisualPropertiesPanel properties = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Dictionary<int, Control> selectionSurfaces = [];
    private readonly System.Windows.Forms.Timer clockTimer = new();
    private readonly ToolTip buttonImageTooltip = new();
    private Label? clockPreview;
    private CalendarPreview? calendarPreview;
    private Control? workspacePreview;
    private string clockFormat = VisualMarkup.ClockHourMinuteFormat;
    private string? clockDateFormat;
    private bool? propertiesBelowPreview;
    private VisualDesignerLayout? displayedLayout;
    private VisualDesignNode? selectedWidget;

    private VisualDesignNode? root;
    private bool hasTextBox;
    private bool hasDocumentPath;
    private int activeDocumentTab;
    private bool bootLayout;
    private string? layoutDirectory;
    private bool terminalAvailable;
    private string? terminalLayoutPath;
    private DropGap? rootAppend;
    private DropGap? activeGap;
    private ToolEntry? dragTool;
    private Rectangle dragThreshold;

    internal VisualDesignerControl()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BackColor = ProjectDialogStyle.Canvas;
        ForeColor = ProjectDialogStyle.Text;

        layout.ColumnStyles.Add(new(SizeType.Absolute, 176));
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new(SizeType.Absolute, 228));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 0));
        layout.Controls.Add(CreateDesignerSidebar(), 0, 0);
        layout.Controls.Add(CreatePreviewViewport(), 1, 0);
        layout.Controls.Add(properties, 2, 0);
        properties.ShowWidget(null);
        properties.PropertyChanged += (id, property, value) => PropertyChanged?.Invoke(id, property, value);
        properties.WallpaperLayerChanged += (index, layer) => WallpaperLayerChanged?.Invoke(index, layer) == true;
        viewport.Padding = new Padding(14);
        previewPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        previewPage.ColumnStyles.Add(previewWidth);
        previewPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        previewPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        viewport.Controls.Add(previewPage);
        viewport.ClientSizeChanged += (_, _) => ResizePreviewPage();
        RegisterDropTarget(previewPage, _ => rootAppend);
        RegisterDropTarget(viewport, _ => rootAppend);
        RegisterSelectionClick(previewPage, () => root);
        RegisterSelectionClick(viewport, () => root);
        layout.ClientSizeChanged += (_, _) => PlaceProperties();
        clockTimer.Tick += (_, _) => UpdateClockPreview();
        VisibleChanged += ClockVisibilityChanged;
        VisibleChanged += ConstraintVisibilityChanged;
        Controls.Add(layout);
    }

    internal event Action<int, int, ToolEntry>? WidgetDropped;
    internal event Action<int>? ButtonActivated;
    internal event Action<int, VisualWidgetProperty, string?>? PropertyChanged;
    internal event Func<int, VisualWallpaperLayer?, bool>? WallpaperLayerChanged;
    internal bool IsEditingProperties => properties.HasTextFocus;
    internal VisualDesignNode? SelectedWidget => selectedWidget;

    internal bool CommitPendingProperties() => properties.CommitPendingEdit();
    internal void ShowPropertyError(string? error) => properties.ShowError(error);

    internal void ShowLayout(VisualDesignerLayout? layout, string? error, int? selectWidget = null,
        bool isBootLayout = false, string? directory = null, bool supportsTerminal = false, string? terminalPath = null)
    {
        displayedLayout = layout;
        root = layout?.Root;
        VisualDesignNode? selection = RefreshWidgetHierarchy(root, selectWidget);
        bootLayout = isBootLayout;
        layoutDirectory = directory;
        terminalAvailable = supportsTerminal;
        terminalLayoutPath = terminalPath;
        hasTextBox = root is not null && ContainsTextBox(root);
        hasDocumentPath = root is not null && ContainsTextBox(root, documentPath: true);
        if (layout?.HasDocumentTabs != true)
            activeDocumentTab = 0;
        toolbox.Enabled = root is { Terminal: false };
        toolbox.Invalidate();
        SetDropCue(null);
        rootAppend = null;
        selectionSurfaces.Clear();
        constraintLinks.Clear();
        constraintCanvases.Clear();
        calculatedConstraintBounds.Clear();
        responsivePreview.Visible = root is not null && ContainsConstraints(root);
        buttonImageTooltip.RemoveAll();
        clockTimer.Stop();
        clockPreview = null;
        calendarPreview = null;
        workspacePreview = null;

        Point scroll = viewport.AutoScrollPosition;
        previewPage.SuspendLayout();
        try
        {
            // The preview owns the native controls for its current snapshot.
            while (previewPage.Controls.Count != 0)
                previewPage.Controls[0].Dispose();

            if (root is null)
            {
                var invalid = MakeText(error ?? "Odpri veljavno postavitev.", Ink);
                invalid.AccessibleRole = AccessibleRole.Alert;
                previewPage.Controls.Add(invalid, 1, 0);
                SelectWidget(null);
                return;
            }

            var windowText = new PreviewText(root.Foreground, root.FontSize, root.LetterSpacing ?? 0);
            Control window = root.Kind == VisualWidgetKind.Form ? BuildForm(root, windowText) :
                root.Role == VisualWidgetRole.Desktop ? BuildDesktop(root, windowText) : BuildWindow(root, windowText);
            previewPage.Controls.Add(window, 1, 0);
            SelectWidget(selection ?? root);
        }
        finally
        {
            ResizePreviewPage();
            previewPage.ResumeLayout(true);
            viewport.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
            RefreshClockTimer();
        }
    }

    private void RefreshClockTimer()
    {
        if (Visible && clockPreview is not null)
        {
            UpdateClockPreview();
            clockTimer.Start();
        }
        else
        {
            clockTimer.Stop();
        }
    }

    private void UpdateClockPreview()
    {
        if (clockPreview is { } preview)
        {
            DateTime now = DateTime.Now;
            string value = now.ToString(clockFormat, CultureInfo.InvariantCulture);
            if (clockDateFormat is { } dateFormat)
                value += Environment.NewLine + now.ToString(dateFormat, CultureInfo.InvariantCulture);
            if (preview.Text != value)
                preview.Text = value;
            if (calendarPreview is { Visible: true } calendar)
                calendar.ShowDate(now.Date);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VisibleChanged -= ClockVisibilityChanged;
            VisibleChanged -= ConstraintVisibilityChanged;
            clockTimer.Dispose();
            buttonImageTooltip.Dispose();
            selectionMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ClockVisibilityChanged(object? sender, EventArgs args) => RefreshClockTimer();

    private void ResizePreviewPage()
    {
        bool isForm = root?.Kind == VisualWidgetKind.Form;
        int maxWidth = root?.Role == VisualWidgetRole.Desktop ? 1024 : root?.Width ?? (isForm ? 520 : 624);
        int availableWidth = Math.Max(1, viewport.ClientSize.Width - viewport.Padding.Horizontal);
        bool hasConstraints = constraintLinks.Count != 0;
        bool constrainArtboard = hasConstraints && !fitResponsivePreview.Checked;
        bool keepFixedForm = isForm && !hasConstraints;
        int width = constrainArtboard ? Scale(Math.Min(root?.Width ?? VisualMarkup.MaxWidgetSize, (int)responsiveWidth.Value)) :
            keepFixedForm ? Scale(maxWidth) : root?.Workspace == true ? availableWidth : Math.Min(availableWidth, Scale(maxWidth));
        if (previewWidth.Width != width)
            previewWidth.Width = width;
        if (workspacePreview is { } preview)
            preview.MinimumSize = new Size(0, Math.Max(0, viewport.ClientSize.Height - viewport.Padding.Vertical));
        Size minimum = keepFixedForm || constrainArtboard ? new Size(width + viewport.Padding.Horizontal, 0) : Size.Empty;
        if (viewport.AutoScrollMinSize != minimum)
            viewport.AutoScrollMinSize = minimum;
        ResizeConstraintCanvases(constrainArtboard);
    }

    private void PlaceProperties()
    {
        bool below = layout.ClientSize.Width < Scale(665);
        if (propertiesBelowPreview == below)
            return;

        propertiesBelowPreview = below;
        layout.SuspendLayout();
        try
        {
            layout.SetColumnSpan(properties, 1);
            layout.SetCellPosition(properties, below ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(2, 0));
            layout.SetColumnSpan(properties, below ? 3 : 1);
            layout.ColumnStyles[0].Width = Scale(below ? 138 : 176);
            layout.ColumnStyles[2].Width = below ? 0 : Scale(228);
            layout.RowStyles[0].Height = below ? 56 : 100;
            layout.RowStyles[1].SizeType = below ? SizeType.Percent : SizeType.Absolute;
            layout.RowStyles[1].Height = below ? 44 : 0;
        }
        finally
        {
            layout.ResumeLayout(true);
        }
    }

    private void SelectWidget(VisualDesignNode? widget, bool extend = false, int[]? restore = null)
    {
        widget = UpdateSelection(widget, extend, restore);
        selectedWidget = widget;
        SynchronizeHierarchySelection(widget);
        if (calendarPreview is { } calendar)
        {
            calendar.Visible = widget?.Kind is VisualWidgetKind.Clock or VisualWidgetKind.Calendar;
            if (calendar.Visible)
                calendar.ShowDate(DateTime.Today);
        }
        properties.ShowWidget(widget, bootLayout, layoutDirectory, hasTextBox,
            hasDocumentPicker: hasDocumentPath && displayedLayout?.ManagedSaveHandler is not null,
            supportsTerminal: terminalAvailable,
            inheritedLetterSpacing: widget is null ? null : displayedLayout?.GetInheritedLetterSpacing(widget.Id),
            constraintParent: widget is null ? null : displayedLayout?.GetParent(widget.Id));
        RefreshConstraintLinks();
        RefreshConstraintInspector();
    }

    private void RegisterWidgetSelection(VisualDesignNode node, Control surface, params Control[] children)
    {
        selectionSurfaces.Add(node.Id, surface);
        PaintEventHandler outline = (_, args) =>
        {
            if (!selectionIds.Contains(node.Id) || surface.Width < 2 || surface.Height < 2)
                return;
            using var pen = new Pen(SelectionOutline, Scale(2));
            if (selectedWidget?.Id != node.Id)
                pen.DashStyle = DashStyle.Dash;
            args.Graphics.DrawRectangle(pen, 1, 1, surface.Width - 2, surface.Height - 2);
        };
        if (surface is SpacedPreviewLabel label)
            label.OverlayPaint += outline;
        else
            surface.Paint += outline;
        RegisterSelectionClick(surface, () => node);
        foreach (Control child in children)
            RegisterSelectionClick(child, () => node);
    }

    private void RegisterSelectionClick(Control control, Func<VisualDesignNode?> resolve) =>
        control.MouseDown += (_, args) =>
        {
            if (args.Button is not (MouseButtons.Left or MouseButtons.Right) || resolve() is not { } node)
                return;
            bool right = args.Button == MouseButtons.Right;
            bool extend = !right && ModifierKeys.HasFlag(Keys.Control);
            Point location = control.PointToScreen(args.Location);
            if (!CommitPendingProperties() || displayedLayout is not { } current)
                return;
            bool keep = right ? selectionIds.Contains(node.Id) : selectedWidget?.Id == node.Id && selectionIds.Count == 1;
            if (!keep)
                SelectWidget(current.GetNode(node.Id), extend);
            if (!viewport.ContainsFocus && !hierarchy.ContainsFocus)
                hierarchy.Focus();
            if (right && selectionActions.Enabled)
                selectionMenu.Show(location);
        };

    private Control CreateToolbox()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 8, 8, 6),
            Margin = Padding.Empty,
            BackColor = ProjectDialogStyle.Surface,
            ColumnCount = 1,
            RowCount = 3,
        };
        panel.RowStyles.Add(new(SizeType.Absolute, 27));
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.RowStyles.Add(new(SizeType.AutoSize));

        var caption = MakeText("Gradniki", ProjectDialogStyle.Text);
        SetHeadingFont(caption, 11);
        panel.Controls.Add(caption, 0, 0);

        toolbox.ItemHeight = Scale(31);
        toolbox.Items.AddRange(Tools);
        toolbox.DrawItem += DrawTool;
        toolbox.MouseDown += (_, args) =>
        {
            int index = toolbox.IndexFromPoint(args.Location);
            dragTool = args.Button == MouseButtons.Left && index >= 0 ? Tools[index] : null;
            Size threshold = SystemInformation.DragSize;
            dragThreshold = new Rectangle(args.X - threshold.Width / 2, args.Y - threshold.Height / 2,
                threshold.Width, threshold.Height);
        };
        toolbox.MouseMove += (_, args) =>
        {
            if (dragTool is not { } tool || args.Button != MouseButtons.Left || dragThreshold.Contains(args.Location))
                return;

            dragTool = null;
            if (CanAdd(tool))
                toolbox.DoDragDrop(new DataObject(DragFormat, tool.DragKey), DragDropEffects.Copy);
        };
        toolbox.MouseUp += (_, _) => dragTool = null;
        toolbox.MouseDoubleClick += (_, args) =>
        {
            if (toolbox.IndexFromPoint(args.Location) >= 0)
                AddSelectedTool();
        };
        toolbox.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Enter)
                return;
            args.SuppressKeyPress = true;
            AddSelectedTool();
        };
        panel.Controls.Add(toolbox, 0, 1);

        var hint = MakeText("Povleci gradnik\nali pritisni Enter.", ProjectDialogStyle.Muted);
        hint.Dock = DockStyle.Top;
        hint.Margin = new Padding(0, 5, 0, 0);
        panel.Controls.Add(hint, 0, 2);
        return panel;
    }

    private void AddSelectedTool()
    {
        if (toolbox.SelectedItem is not ToolEntry tool || !CanAdd(tool))
            return;

        VisualDesignNode? container = tool.Kind switch
        {
            VisualWidgetKind.Clock => AvailableClockTaskbar,
            VisualWidgetKind.Calendar => AvailableCalendarClock,
            _ when !terminalAvailable && selectedWidget?.Kind == VisualWidgetKind.StackPanel => selectedWidget,
            _ when selectedWidget?.Field is not null => displayedLayout?.GetParent(selectedWidget.Id),
            _ when selectedWidget?.Kind == VisualWidgetKind.ConstraintLayout => selectedWidget,
            _ when selectedWidget?.Constraints is not null => displayedLayout?.GetParent(selectedWidget.Id),
            _ => root,
        };
        if (container is not null && CanInsertTool(container, tool.Kind))
            WidgetDropped?.Invoke(container.Id, container.Children.Count, tool);
    }

    private void DrawTool(object? sender, DrawItemEventArgs args)
    {
        if (args.Index < 0)
            return;

        bool selected = (args.State & DrawItemState.Selected) != 0;
        bool available = CanAdd(Tools[args.Index]);
        Color background = selected ? ProjectDialogStyle.Selection : ProjectDialogStyle.Canvas;
        Rectangle tile = new(args.Bounds.X, args.Bounds.Y, args.Bounds.Width, args.Bounds.Height - Scale(3));
        using var fill = new SolidBrush(background);
        args.Graphics.FillRectangle(fill, tile);
        Rectangle text = Rectangle.Inflate(tile, -Scale(8), 0);
        TextRenderer.DrawText(args.Graphics, Tools[args.Index].Name, toolbox.Font, text,
            available ? ProjectDialogStyle.Text : ProjectDialogStyle.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (selected)
            ControlPaint.DrawFocusRectangle(args.Graphics, tile, ProjectDialogStyle.Text, background);
    }

    private Control BuildWindow(VisualDesignNode window, PreviewText text)
    {
        var card = MakeRows(PreviewColor(window.Background, Color.White));
        card.Padding = new Padding(Scale(window.Workspace ? 9 : 18));
        Label title = BuildWindowTitle(window);
        AddRow(card, title);
        Control contents = window.Terminal ? new Panel
        {
            AccessibleName = "Terminal",
            BackColor = PreviewColor(window.Background, Color.FromArgb(15, 23, 30)),
            Dock = DockStyle.Top,
            Height = Scale(window.Height is int height ? Math.Max(1, height - 90) : 180),
            Margin = Padding.Empty,
        } : BuildContainer(window, text);
        AddRow(card, contents);
        if (window.Workspace)
            workspacePreview = card;
        else
            SetWidgetSize(card, width: null, height: window.Height);
        RoundPreview(card, window.CornerRadius);
        if (!window.Terminal)
        {
            rootAppend = contents.Controls.OfType<DropGap>().Last();
            RegisterDropTarget(title, _ => rootAppend);
            RegisterDropTarget(card, _ => rootAppend);
        }
        RegisterWidgetSelection(window, card, title, contents);
        return card;
    }

    private Control BuildForm(VisualDesignNode form, PreviewText text)
    {
        var frame = MakeRows(PreviewColor(form.Background, Color.White));
        frame.AccessibleName = form.Text;
        TableLayoutPanel titlebar = BuildFormTitlebar(form);
        AddRow(frame, titlebar);

        var body = MakeRows(Color.Transparent);
        body.Padding = new Padding(Scale(20));
        Control contents = form.Terminal ? new Panel
        {
            AccessibleName = "Terminal",
            BackColor = Color.FromArgb(16, 25, 30),
            Dock = DockStyle.Top,
            Height = Scale(Math.Max(1, (form.Height ?? 576) - 82)),
            Margin = Padding.Empty,
        } : BuildContainer(form, text);
        AddRow(body, contents);
        AddRow(frame, body);
        SetWidgetSize(frame, width: null, height: form.Height);
        RoundPreview(frame, form.CornerRadius);

        Control[] chromeSurfaces = [titlebar, body, .. titlebar.Controls.Cast<Control>()];
        if (!form.Terminal)
        {
            rootAppend = contents.Controls.OfType<DropGap>().Last();
            foreach (Control surface in chromeSurfaces)
                RegisterDropTarget(surface, _ => rootAppend);
            RegisterDropTarget(frame, _ => rootAppend);
        }
        RegisterWidgetSelection(form, frame, [contents, .. chromeSurfaces]);
        return frame;
    }

    private TableLayoutPanel BuildFormTitlebar(VisualDesignNode form)
    {
        var bar = new TableLayoutPanel
        {
            AccessibleName = "Naslovna vrstica obrazca",
            BackColor = PreviewColor(form.TitleBarBackground, FormHeader),
            Dock = DockStyle.Top,
            Height = Scale(36),
            Margin = Padding.Empty,
            Padding = new Padding(Scale(11), 0, Scale(5), 0),
            ColumnCount = 4,
            RowCount = 1,
        };
        bar.ColumnStyles.Add(new(SizeType.Percent, 100));
        bar.RowStyles.Add(new(SizeType.Percent, 100));

        var title = MakeText(form.Text, PreviewColor(form.TitleBarForeground, FormInk), Scale(form.LetterSpacing ?? 0));
        title.AutoSize = false;
        title.AutoEllipsis = true;
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        SetHeadingFont(title, Math.Min(form.FontSize ?? 24, 24) * .75f);
        bar.Controls.Add(title, 0, 0);

        Color controls = PreviewColor(form.ControlBackground, FormButton);
        AddGlyph("−", "Pomanjšaj", controls);
        AddGlyph("□", "Povečaj", controls);
        AddGlyph("×", "Zapri", PreviewColor(form.CloseBackground, FormClose));
        return bar;

        void AddGlyph(string glyph, string name, Color background)
        {
            Label control = MakeText(glyph, PreviewColor(form.ControlForeground, FormInk));
            control.AccessibleName = name;
            control.AutoSize = false;
            control.BackColor = background;
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(Scale(4), Scale(5), 0, Scale(5));
            control.TextAlign = ContentAlignment.MiddleCenter;
            SetHeadingFont(control, 12);
            int column = bar.ColumnStyles.Count;
            bar.ColumnStyles.Add(new(SizeType.Absolute, Scale(40)));
            bar.Controls.Add(control, column, 0);
        }
    }

    private Control BuildDesktop(VisualDesignNode desktop, PreviewText text)
    {
        var preview = new Panel { Dock = DockStyle.Top, Margin = Padding.Empty };
        (Bitmap? wallpaper, string? wallpaperError) = DesktopWallpaper.LoadPreview(layoutDirectory, desktop);
        var screen = new DesktopPreviewPanel(wallpaper, desktop.WallpaperCover, wallpaperError)
        {
            AccessibleName = "Namizje",
            Dock = DockStyle.Fill,
            BackColor = PreviewColor(desktop.Background, PreviewBackground),
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
        };
        screen.ColumnStyles.Add(new(SizeType.Percent, 100));
        screen.RowStyles.Add(new(SizeType.Percent, 100));
        screen.RowStyles.Add(new(SizeType.AutoSize));
        screen.RowStyles.Add(new(SizeType.AutoSize));
        preview.Controls.Add(screen);
        RoundPreview(screen, desktop.CornerRadius);
        preview.ClientSizeChanged += (_, _) => ResizeScreen();
        ResizeScreen();

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            ColumnCount = 3,
            RowCount = 3,
            Margin = Padding.Empty,
        };
        body.ColumnStyles.Add(new(SizeType.Percent, 16));
        body.ColumnStyles.Add(new(SizeType.Percent, 68));
        body.ColumnStyles.Add(new(SizeType.Percent, 16));
        body.RowStyles.Add(new(SizeType.Percent, 50));
        body.RowStyles.Add(new(SizeType.AutoSize));
        body.RowStyles.Add(new(SizeType.Percent, 50));

        TableLayoutPanel content = MakeRows(Color.Transparent);
        Label title = BuildWindowTitle(desktop);
        title.TextAlign = ContentAlignment.MiddleCenter;
        AddRow(content, title);
        TableLayoutPanel widgets = BuildContainer(desktop, text);
        AddRow(content, widgets);
        body.Controls.Add(content, 1, 1);
        screen.Controls.Add(body, 0, 0);

        rootAppend = widgets.Controls.OfType<DropGap>().Last();
        RegisterDropTarget(body, _ => rootAppend);
        RegisterDropTarget(title, _ => rootAppend);
        RegisterWidgetSelection(desktop, screen, body, title, widgets);

        VisualDesignNode? menu = desktop.Children.FirstOrDefault(node => node.Role == VisualWidgetRole.StartMenu);
        if (menu is not null)
        {
            AddDesktopShortcutPreview(body, desktop, menu);
            Control menuPreview = BuildWidget(menu, text);
            menuPreview.Margin = new Padding(Scale(12), Scale(12), Scale(12), Scale(12));
            screen.Controls.Add(menuPreview, 0, 1);
        }

        VisualDesignNode? taskbar = desktop.Children.FirstOrDefault(node => node.Role == VisualWidgetRole.Taskbar);
        if (taskbar is not null)
        {
            Control taskbarPreview = BuildTaskbar(taskbar, text);
            screen.Controls.Add(taskbarPreview, 0, 2);
            VisualDesignNode? clock = taskbar.Children.FirstOrDefault(node => node.Kind == VisualWidgetKind.Clock);
            if (clock is not null)
                AddCalendarPreview(preview, taskbarPreview, clock);
        }

        return preview;

        void ResizeScreen()
        {
            int height = Math.Max(Scale(340), preview.Width * 3 / 4);
            if (preview.Height != height)
                preview.Height = height;
        }
    }

    private sealed class DesktopPreviewPanel(Bitmap? wallpaper, bool cover, string? wallpaperError) : TableLayoutPanel
    {
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Rectangle bounds = ClientRectangle;
            if (bounds.Width == 0 || bounds.Height == 0)
                return;
            if (wallpaper is null)
            {
                if (wallpaperError is not null)
                    TextRenderer.DrawText(e.Graphics, $"Ozadja ni bilo mogoče prikazati. {wallpaperError}",
                        Font, Rectangle.Inflate(bounds, -12, -12), Color.MistyRose,
                        TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.WordBreak);
                return;
            }

            GraphicsState state = e.Graphics.Save();
            try
            {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (cover)
                {
                    float scale = Math.Max((float)bounds.Width / wallpaper.Width, (float)bounds.Height / wallpaper.Height);
                    float width = bounds.Width / scale;
                    float height = bounds.Height / scale;
                    e.Graphics.DrawImage(wallpaper, bounds, (wallpaper.Width - width) / 2, (wallpaper.Height - height) / 2,
                        width, height, GraphicsUnit.Pixel);
                }
                else
                {
                    e.Graphics.DrawImage(wallpaper, bounds);
                }
            }
            finally
            {
                e.Graphics.Restore(state);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                wallpaper?.Dispose();
            base.Dispose(disposing);
        }
    }

    private Control BuildTaskbar(VisualDesignNode taskbar, PreviewText inherited)
    {
        var text = new PreviewText(taskbar.Foreground ?? inherited.Foreground, taskbar.FontSize ?? inherited.FontSize,
            taskbar.LetterSpacing ?? inherited.LetterSpacing);
        VisualDesignNode? clock = taskbar.Children.FirstOrDefault(node => node.Kind == VisualWidgetKind.Clock);
        Label? display = clock is null ? null : BuildClock(clock, text);
        var bar = new TableLayoutPanel
        {
            AccessibleName = "Opravilna vrstica",
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = 1,
            Height = taskbar.Height is int height ? Scale(height) : Math.Max(Scale(56), (display?.Height ?? 0) + Scale(16)),
            BackColor = PreviewColor(taskbar.Background, PreviewGroup),
            Padding = new Padding(Scale(12), 0, Scale(12), 0),
            Margin = Padding.Empty,
        };
        bar.ColumnStyles.Add(new(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new(SizeType.AutoSize));
        bar.RowStyles.Add(new(SizeType.Percent, 100));
        RoundPreview(bar, taskbar.CornerRadius);
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, Scale(9), 0, 0),
            Margin = Padding.Empty,
        };
        bar.Controls.Add(actions, 0, 0);

        DropGap before = AddTaskbarGap(0);
        for (int index = 0; index < taskbar.Children.Count; index++)
        {
            VisualDesignNode node = taskbar.Children[index];
            if (node.Kind == VisualWidgetKind.Clock)
                continue;
            Control widget = BuildWidget(node, text);
            widget.Dock = DockStyle.None;
            widget.Margin = new Padding(0, 0, Scale(3), 0);
            actions.Controls.Add(widget);
            DropGap after = AddTaskbarGap(index + 1);
            if (node.Kind != VisualWidgetKind.StackPanel)
                RegisterWidgetDropTarget(widget, before, after, horizontal: true);
            before = after;
        }

        DropGap append = before;
        RegisterDropTarget(bar, _ => append);
        RegisterDropTarget(actions, _ => append);
        RegisterWidgetSelection(taskbar, bar, actions);
        if (display is not null)
        {
            bar.Controls.Add(display, 1, 0);
            RegisterDropTarget(display, _ => append, clock);
        }
        return bar;

        DropGap AddTaskbarGap(int index)
        {
            var gap = new DropGap(taskbar.Id, index, horizontal: true)
            {
                Dock = DockStyle.None,
                Width = Scale(9),
                Height = Math.Max(1, bar.Height - actions.Padding.Vertical),
            };
            actions.Controls.Add(gap);
            RegisterDropTarget(gap, _ => gap);
            RegisterSelectionClick(gap, () => taskbar);
            return gap;
        }
    }

    private Label BuildClock(VisualDesignNode clock, PreviewText inherited)
    {
        clockFormat = clock.ClockFormat;
        clockDateFormat = clock.ClockDateFormat;
        bool showSeconds = clockFormat == VisualMarkup.ClockHourMinuteSecondFormat;
        clockTimer.Interval = showSeconds ? 250 : 1000;
        string sample = showSeconds ? "88:88:88" : "88:88";
        if (clockDateFormat is { } dateFormat)
            sample += Environment.NewLine + dateFormat.Replace('d', '8').Replace('M', '8').Replace('y', '8');
        Label display = MakeText(sample, PreviewColor(clock.Foreground ?? inherited.Foreground, FormInk),
            Scale(clock.LetterSpacing ?? inherited.LetterSpacing));
        display.AccessibleName = "Ura";
        display.BackColor = PreviewColor(clock.Background, Color.Transparent);
        display.TextAlign = ContentAlignment.MiddleCenter;
        SetPreviewFont(display, clock.FontSize ?? inherited.FontSize);
        display.Size = display.GetPreferredSize(Size.Empty);
        display.AutoSize = false;
        SetWidgetSize(display, clock.Width, clock.Height);
        display.Dock = DockStyle.None;
        display.Anchor = AnchorStyles.Right;
        clockPreview = display;
        UpdateClockPreview();
        RegisterWidgetSelection(clock, display);
        return display;
    }

    private Label BuildWindowTitle(VisualDesignNode window)
    {
        var title = MakeText(window.Text, PreviewColor(window.Foreground, Ink), Scale(window.LetterSpacing ?? 0));
        SetHeadingFont(title, window.FontSize is int titleSize ? titleSize * .75f : 19);
        return title;
    }

    private TableLayoutPanel BuildContainer(VisualDesignNode container, PreviewText inherited)
    {
        var panel = MakeRows(Color.Transparent);
        bool horizontal = container.Orientation == VisualOrientation.Horizontal;
        if (horizontal)
        {
            panel.RowCount = 1;
            panel.RowStyles.Add(new(SizeType.AutoSize));
            panel.ColumnStyles.Clear();
            panel.ColumnStyles.Add(new(SizeType.Percent, 50));
        }
        panel.AccessibleName = container.Kind switch
        {
            VisualWidgetKind.Window => "Elementi okna",
            VisualWidgetKind.Form => "Elementi obrazca",
            _ => "StackPanel",
        };
        var before = AddDropGap(panel, container.Id, 0, horizontal);
        for (int index = 0; index < container.Children.Count; index++)
        {
            VisualDesignNode node = container.Children[index];
            if (container.Role == VisualWidgetRole.Desktop && node.Role != VisualWidgetRole.None)
                continue;

            Control widget = BuildWidget(node, inherited);
            AddContainerControl(panel, widget, horizontal);
            DropGap after = AddDropGap(panel, container.Id, index + 1, horizontal);
            if (node.Kind is not (VisualWidgetKind.StackPanel or VisualWidgetKind.ConstraintLayout))
                RegisterWidgetDropTarget(widget, before, after, horizontal);
            before = after;
        }

        DropGap append = before;
        RegisterDropTarget(panel, _ => append);
        if (ReferenceEquals(append, panel.Controls[0]))
        {
            var empty = MakeText("Spusti gradnik sem", QuietInk);
            empty.Padding = new Padding(Scale(8));
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.BackColor = PreviewGroup;
            AddContainerControl(panel, empty, horizontal);
            RegisterDropTarget(empty, _ => append);
            RegisterSelectionClick(empty, () => container);
        }
        if (horizontal)
        {
            panel.ColumnCount++;
            panel.ColumnStyles.Add(new(SizeType.Percent, 50));
        }

        return panel;
    }

    private static void AddContainerControl(TableLayoutPanel panel, Control control, bool horizontal)
    {
        if (!horizontal)
        {
            AddRow(panel, control);
            return;
        }

        control.Dock = DockStyle.None;
        control.Anchor = AnchorStyles.None;
        int column = panel.ColumnCount++;
        panel.ColumnStyles.Add(new(SizeType.AutoSize));
        panel.Controls.Add(control, column, 0);
    }

    private Control BuildWidget(VisualDesignNode node, PreviewText inherited)
    {
        var text = new PreviewText(node.Foreground ?? inherited.Foreground, node.FontSize ?? inherited.FontSize,
            node.LetterSpacing ?? inherited.LetterSpacing);
        switch (node.Kind)
        {
            case VisualWidgetKind.ConstraintLayout:
                return BuildConstraintPreview(node, text);

            case VisualWidgetKind.StackPanel:
                var group = MakeRows(PreviewColor(node.Background, PreviewGroup));
                bool isMenu = node.Role == VisualWidgetRole.StartMenu;
                group.Padding = isMenu ? new Padding(Scale(12)) : new Padding(Scale(9), Scale(5), Scale(9), Scale(8));
                var heading = isMenu || node.Orientation == VisualOrientation.Horizontal
                    ? null
                    : MakeText("StackPanel", PreviewColor(text.Foreground, QuietInk));
                if (heading is not null)
                    AddRow(group, heading);
                TableLayoutPanel container = BuildContainer(node, text);
                AddRow(group, container);
                SetWidgetSize(group, node.Width ?? (isMenu ? 288 : null), node.Height);
                RoundPreview(group, node.CornerRadius);
                var append = container.Controls.OfType<DropGap>().Last();
                RegisterDropTarget(group, _ => append);
                if (heading is not null)
                {
                    RegisterDropTarget(heading, _ => append);
                    RegisterSelectionClick(heading, () => node);
                }
                RegisterWidgetSelection(node, group, container);
                return group;

            case VisualWidgetKind.TabStrip:
                return BuildDocumentTabs(node, text);

            case VisualWidgetKind.InstalledApps:
                return BuildInstalledAppsPreview(node, text.LetterSpacing);
            case VisualWidgetKind.FileExplorer:
                return BuildFileExplorerPreview(node);

            case VisualWidgetKind.PixelCanvas:
                var canvas = new Panel
                {
                    AccessibleName = node.CanvasReadOnly ? "Pregled slike" : "Platno za risanje",
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = node.CanvasReadOnly ? PreviewGroup : Color.White,
                };
                SetWidgetSize(canvas, node.Width ?? 480, node.Height ?? 336);
                RegisterWidgetSelection(node, canvas);
                return canvas;

            case VisualWidgetKind.TextBox:
                var field = MakeRows(Color.Transparent);
                var label = MakeText(node.Text, PreviewColor(text.Foreground, Ink), Scale(text.LetterSpacing));
                SetPreviewFont(label, text.FontSize);
                AddRow(field, label);
                var input = new TextBox
                {
                    AccessibleName = node.Text,
                    Text = node.Placeholder ?? string.Empty,
                    ForeColor = Color.FromArgb(unchecked((int)0xFF000000) | VisualMarkup.ResolveInputForeground(node)),
                    BackColor = PreviewColor(node.Background, Color.White),
                    BorderStyle = BorderStyle.FixedSingle,
                    Dock = DockStyle.Top,
                    ReadOnly = true,
                    Multiline = node.Multiline,
                    ScrollBars = node.Multiline ? ScrollBars.Vertical : ScrollBars.None,
                    AutoSize = !node.Multiline && node.Height is null,
                    TabStop = false,
                    Margin = new Padding(0, Scale(3), 0, 0),
                };
                SetPreviewFont(input, text.FontSize);
                SetWidgetSize(input, node.Width, node.Height ?? (node.Multiline ? 144 : (int?)null));
                RoundPreview(input, node.CornerRadius);
                AddRow(field, input);
                RegisterWidgetSelection(node, field, label, input);
                return field;

            case VisualWidgetKind.Button:
                var row = MakeRows(Color.Transparent);
                string? eventName = node.FileDialog == VisualFileDialog.SaveAs ? displayedLayout?.ManagedSaveHandler : node.Handler;
                var button = new PreviewButton
                {
                    Text = node.Text,
                    AccessibleName = node.Text,
                    AccessibleDescription = eventName is not null ? $"Dvoklik ali Enter odpre dogodek {eventName}." :
                        node.OpenLayout is { } target ? $"Dvoklik ali Enter odpre postavitev {target}." :
                            "Dvoklik ali Enter ustvari dogodek.",
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Anchor = AnchorStyles.Left,
                    Padding = new Padding(Scale(10), Scale(3), Scale(10), Scale(3)),
                    Margin = Padding.Empty,
                    UseMnemonic = false,
                    MinimumSize = new Size(Scale(node.IsTaskbarLauncher ? 28 : 62), Scale(node.IsTaskbarLauncher ? 28 : 33)),
                    BackColor = PreviewColor(node.Background, PreviewAccent),
                    ForeColor = PreviewColor(node.Foreground, Color.White),
                    FlatStyle = FlatStyle.Flat,
                    UseVisualStyleBackColor = false,
                };
                button.FlatAppearance.BorderSize = 0;
                SetPreviewFont(button, text.FontSize);
                RoundPreview(button, node.CornerRadius);
                if ((LoadButtonImage(node) ?? (node.IsTaskbarLauncher ? LoadInstalledAppsActionIcon("action-launch.png") : null)) is { } icon)
                {
                    if (node.ShowButtonImageCaption)
                    {
                        button.Image = icon;
                        button.ImageAlign = ContentAlignment.MiddleLeft;
                        button.TextAlign = ContentAlignment.MiddleLeft;
                        button.TextImageRelation = TextImageRelation.ImageBeforeText;
                    }
                    else
                    {
                        button.Text = string.Empty;
                        button.Padding = Padding.Empty;
                        button.BackgroundImage = icon;
                        button.BackgroundImageLayout = ImageLayout.Center;
                    }
                    SetWidgetSize(button, node.Width ?? (node.IsTaskbarLauncher ? FreestandingVisualLayout.TaskbarPinDefaultWidth : 104),
                        node.Height ?? (node.IsTaskbarLauncher ? FreestandingVisualLayout.TaskbarPinDefaultHeight : 44));
                    buttonImageTooltip.SetToolTip(button, node.Text);
                    button.Disposed += (_, _) => icon.Dispose();
                }
                else
                    SetWidgetSize(button, node.Width, node.Height);
                button.SetPreviewLetterSpacing(Scale(text.LetterSpacing));
                button.Activated += () => ButtonActivated?.Invoke(node.Id);
                AddRow(row, button);
                RegisterWidgetSelection(node, button, row);
                return row;

            default:
                var block = MakeText(node.Text, PreviewColor(text.Foreground, Ink), Scale(text.LetterSpacing));
                block.BackColor = PreviewColor(node.Background, Color.Transparent);
                SetPreviewFont(block, text.FontSize);
                SetWidgetSize(block, node.Width, node.Height);
                RoundPreview(block, node.CornerRadius);
                RegisterWidgetSelection(node, block);
                return block;
        }
    }

    private Control BuildDocumentTabs(VisualDesignNode node, PreviewText text)
    {
        var tabs = new FlowLayoutPanel
        {
            AccessibleName = "Zavihki dokumentov",
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = PreviewColor(node.Background, PreviewGroup),
            Padding = new Padding(Scale(3)),
            Margin = Padding.Empty,
        };
        int height = node.Height ?? 42;
        SetWidgetSize(tabs, node.Width, height);
        RoundPreview(tabs, node.CornerRadius);
        activeDocumentTab = Math.Min(activeDocumentTab, node.TabLabels.Count - 1);
        bool managed = node.SaveDocument is not null;
        var buttons = new List<Button>(node.TabLabels.Count);
        foreach (string label in node.TabLabels)
        {
            int index = buttons.Count;
            var button = new SpacedPreviewButton
            {
                Text = managed ? $"{label}    ×" : label,
                AccessibleName = label,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(Scale(50), Math.Max(1, Scale(height) - tabs.Padding.Vertical)),
                Padding = new Padding(Scale(7), 0, Scale(7), 0),
                Margin = new Padding(0, 0, Scale(4), 0),
                UseMnemonic = false,
                UseVisualStyleBackColor = false,
                FlatStyle = FlatStyle.Flat,
                ForeColor = PreviewColor(text.Foreground, Ink),
            };
            SetPreviewFont(button, text.FontSize);
            button.SetPreviewLetterSpacing(Scale(text.LetterSpacing));
            button.Click += (_, _) =>
            {
                if (!CommitPendingProperties() || tabs.IsDisposed || displayedLayout is not { } current)
                    return;
                activeDocumentTab = index;
                UpdateActiveTab();
                SelectWidget(current.GetNode(node.Id));
            };
            buttons.Add(button);
            tabs.Controls.Add(button);
        }
        if (managed)
        {
            tabs.Controls.Add(new Button
            {
                Text = "+",
                AccessibleName = "Nov zavihek",
                AccessibleDescription = "Gumb za nov zavihek med izvajanjem.",
                Size = new Size(Scale(36), Math.Max(1, Scale(height) - tabs.Padding.Vertical)),
                Margin = Padding.Empty,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = PreviewColor(text.Foreground, Ink),
            });
        }
        UpdateActiveTab();
        RegisterWidgetSelection(node, tabs, [.. tabs.Controls.Cast<Control>()]);
        return tabs;

        void UpdateActiveTab()
        {
            for (int index = 0; index < buttons.Count; index++)
            {
                bool active = index == activeDocumentTab;
                buttons[index].BackColor = active ? Color.FromArgb(215, 237, 232) : Color.White;
                buttons[index].FlatAppearance.BorderColor = active ? PreviewAccent : Color.FromArgb(188, 207, 204);
                buttons[index].AccessibleDescription = active ? "Aktivni zavihek predogleda." : "Klikni za izbiro zavihka predogleda.";
            }
        }
    }

    private void RoundPreview(Control control, int? cornerRadius)
    {
        if (cornerRadius is not int radius || radius == 0)
            return;

        UpdateRegion();
        control.SizeChanged += (_, _) => UpdateRegion();
        control.Disposed += (_, _) => control.Region = null;

        void UpdateRegion()
        {
            int width = control.Width;
            int height = control.Height;
            int diameter = Math.Min(Scale(radius) * 2, Math.Min(width, height));
            if (diameter < 2)
            {
                control.Region = null;
                return;
            }

            using var outline = new GraphicsPath();
            outline.AddArc(0, 0, diameter, diameter, 180, 90);
            outline.AddArc(width - diameter, 0, diameter, diameter, 270, 90);
            outline.AddArc(width - diameter, height - diameter, diameter, diameter, 0, 90);
            outline.AddArc(0, height - diameter, diameter, diameter, 90, 90);
            outline.CloseFigure();
            control.Region = new Region(outline);
        }
    }

    private Bitmap? LoadButtonImage(VisualDesignNode button)
    {
        if (layoutDirectory is not { } directory || button.ButtonImage is not { } image ||
            !VisualMarkup.TryResolveButtonImagePath(directory, image, out string? path))
            return null;

        try
        {
            BootPng.Load(path, 2 * 1024 * 1024, 1024, out byte[] bytes);
            using var stream = new MemoryStream(bytes, writable: false);
            using Image source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
            int maxWidth = Scale(Math.Clamp((button.Width ?? 104) - 12, 1, 192));
            int maxHeight = Scale(Math.Clamp((button.Height ?? 44) - 8, 1, 192));
            double scale = Math.Min(1, Math.Min((double)maxWidth / source.Width, (double)maxHeight / source.Height));
            return new Bitmap(source, Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)));
        }
        catch (Exception exception) when (exception is NativeCompilationException or ArgumentException or ExternalException)
        {
            return null;
        }
    }

    private static Color PreviewColor(string? hex, Color automatic) => hex is null ? automatic : ColorTranslator.FromHtml(hex);

    private static void SetPreviewFont(Control control, int? pixels)
    {
        if (pixels is int size)
            UseFont(control, new Font(control.Font.FontFamily, size * .75f, control.Font.Style));
    }

    private void SetWidgetSize(Control control, int? width, int? height)
    {
        if (width is null && height is null)
            return;

        int targetWidth = width is int w ? Scale(w) : 0;
        int targetHeight = height is int h ? Scale(h) : 0;
        control.MinimumSize = new Size(width is null ? control.MinimumSize.Width : targetWidth,
            height is null ? control.MinimumSize.Height : targetHeight);
        control.MaximumSize = new Size(targetWidth, targetHeight);
        if (width is not null)
        {
            control.Dock = DockStyle.None;
            control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            control.Width = targetWidth;
        }
        if (height is not null)
            control.Height = targetHeight;
    }

    private void RegisterWidgetDropTarget(Control widget, DropGap before, DropGap after, bool horizontal = false)
    {
        DropGap Resolve(DragEventArgs args)
        {
            Point position = widget.PointToClient(new Point(args.X, args.Y));
            bool firstHalf = horizontal ? position.X < widget.Width / 2 : position.Y < widget.Height / 2;
            return firstHalf ? before : after;
        }
        RegisterDropTarget(widget, Resolve);
        foreach (Control child in widget.Controls)
            RegisterDropTarget(child, Resolve);
    }

    private DropGap AddDropGap(TableLayoutPanel panel, int containerId, int index, bool horizontal)
    {
        var gap = new DropGap(containerId, index, horizontal)
        {
            Height = Scale(horizontal ? 32 : 9),
        };
        if (horizontal)
            gap.Width = Scale(9);
        AddContainerControl(panel, gap, horizontal);
        RegisterDropTarget(gap, _ => gap);
        return gap;
    }

    private void RegisterDropTarget(Control control, Func<DragEventArgs, DropGap?> resolve, VisualDesignNode? clock = null)
    {
        control.AllowDrop = true;
        control.DragEnter += UpdateDrop;
        control.DragOver += UpdateDrop;
        control.DragLeave += (_, _) => SetDropCue(null);
        control.DragDrop += (_, args) =>
        {
            SetDropCue(null);
            if (ResolveTarget(args, out ToolEntry? tool) is { } target && tool is not null)
            {
                args.Effect = DragDropEffects.Copy;
                WidgetDropped?.Invoke(target.ContainerId, target.Index, tool);
            }
        };

        void UpdateDrop(object? sender, DragEventArgs args)
        {
            var target = ResolveTarget(args, out _);
            args.Effect = target is not null ? DragDropEffects.Copy : DragDropEffects.None;
            SetDropCue(target?.Cue);
        }

        (int ContainerId, int Index, DropGap? Cue)? ResolveTarget(DragEventArgs args, out ToolEntry? tool)
        {
            tool = GetDragTool(args);
            if (tool is null)
                return null;
            if (tool.Kind == VisualWidgetKind.Calendar)
                return clock is not null && VisualDesignerLayout.CanInsertCalendar(clock) ? (clock.Id, 0, null) : null;
            if (resolve(args) is not { } target || tool.Kind == VisualWidgetKind.Clock && target.ContainerId != AvailableClockTaskbar?.Id)
                return null;
            if (displayedLayout is not { } current || !CanInsertTool(current.GetNode(target.ContainerId), tool.Kind))
                return null;
            return (target.ContainerId, target.Index, target);
        }
    }

    private ToolEntry? GetDragTool(DragEventArgs args)
    {
        if ((args.AllowedEffect & DragDropEffects.Copy) == 0 || args.Data?.GetDataPresent(DragFormat, false) != true ||
            args.Data.GetData(DragFormat, false) is not string key)
            return null;
        ToolEntry? tool = Tools.FirstOrDefault(entry => entry.DragKey == key);
        return tool is not null && CanAdd(tool) ? tool : null;
    }

    private bool CanAdd(ToolEntry tool) => root is { Terminal: false } && (tool.Kind switch
    {
        VisualWidgetKind.StackPanel or VisualWidgetKind.TextBlock => true,
        VisualWidgetKind.ConstraintLayout => !bootLayout && root.Role == VisualWidgetRole.None && !root.ProcessWindow,
        VisualWidgetKind.Guideline => constraintLinks.Count != 0,
        VisualWidgetKind.Button => !bootLayout,
        VisualWidgetKind.TextBox when tool.DocumentPath => displayedLayout?.HasDocumentTabs == true && !hasDocumentPath,
        VisualWidgetKind.TextBox when tool.NamedField => !terminalAvailable && !bootLayout && !root.ProcessWindow &&
            root.Role != VisualWidgetRole.Desktop && displayedLayout?.HasDocumentTabs == false,
        VisualWidgetKind.TextBox => !bootLayout && root.Role != VisualWidgetRole.Desktop && !hasTextBox,
        VisualWidgetKind.TabStrip => !bootLayout && (root.Kind == VisualWidgetKind.Form || root.Workspace) &&
            hasTextBox && displayedLayout is { HasDocumentTabs: false, FieldNames.Count: 0 },
        VisualWidgetKind.PixelCanvas or VisualWidgetKind.InstalledApps or VisualWidgetKind.FileExplorer => terminalAvailable && !bootLayout &&
            root.Role == VisualWidgetRole.None && !root.ProcessWindow,
        VisualWidgetKind.Clock => AvailableClockTaskbar is not null,
        VisualWidgetKind.Calendar => AvailableCalendarClock is not null,
        _ => false,
    });

    private bool CanInsertTool(VisualDesignNode container, VisualWidgetKind kind)
    {
        if (kind == VisualWidgetKind.Guideline)
            return container.Kind == VisualWidgetKind.ConstraintLayout;
        if (!terminalAvailable)
            return true;
        if (kind == VisualWidgetKind.ConstraintLayout)
            return container.Id == root?.Id && container.Children.Count == 0;
        if (container.Kind == VisualWidgetKind.ConstraintLayout)
            return kind is VisualWidgetKind.Button or VisualWidgetKind.TextBlock;
        return container.Id != root?.Id || container.Children.All(child => child.Kind != VisualWidgetKind.ConstraintLayout);
    }

    private VisualDesignNode? AvailableClockTaskbar => root?.Children.FirstOrDefault(VisualDesignerLayout.CanInsertClock);

    private VisualDesignNode? AvailableCalendarClock => root?.Children
        .FirstOrDefault(node => node.Role == VisualWidgetRole.Taskbar)?.Children.FirstOrDefault(VisualDesignerLayout.CanInsertCalendar);

    private void SetDropCue(DropGap? gap)
    {
        if (ReferenceEquals(gap, activeGap))
            return;
        activeGap?.Highlight(false);
        activeGap = gap;
        activeGap?.Highlight(true);
    }

    private int Scale(int value) => LogicalToDeviceUnits(value);

    private static bool ContainsTextBox(VisualDesignNode node, bool documentPath = false) =>
        node.Kind == VisualWidgetKind.TextBox && node.Field is null && node.DocumentPath == documentPath ||
        node.Children.Any(child => ContainsTextBox(child, documentPath));

    private static TableLayoutPanel MakeRows(Color background)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = background,
            ColumnCount = 1,
            Margin = Padding.Empty,
        };
        panel.ColumnStyles.Add(new(SizeType.Percent, 100));
        return panel;
    }

    private static void AddRow(TableLayoutPanel panel, Control control)
    {
        int index = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(control, 0, index);
    }

    private static Label MakeText(string text, Color color, int spacing = 0)
    {
        Label label = spacing == 0 ? new Label() : new SpacedPreviewLabel(spacing);
        label.Text = text;
        label.ForeColor = color;
        label.UseMnemonic = false;
        label.Dock = DockStyle.Top;
        label.AutoSize = true;
        label.Margin = Padding.Empty;
        return label;
    }

    private static void SetHeadingFont(Control label, float size) =>
        UseFont(label, new Font("Segoe UI", size, FontStyle.Bold));

    private static void UseFont(Control label, Font font)
    {
        label.Font = font;
        label.Disposed += (_, _) => font.Dispose();
    }

    private readonly record struct PreviewText(string? Foreground, int? FontSize, int LetterSpacing);

    internal sealed record ToolEntry(VisualWidgetKind Kind, string Name, bool DocumentPath = false, bool NamedField = false)
    {
        internal string DragKey => DocumentPath ? nameof(DocumentPath) : NamedField ? nameof(NamedField) : Kind.ToString();
        public override string ToString() => Name;
    }

    private sealed class DropGap : Panel
    {
        private readonly bool horizontal;
        private bool highlighted;

        internal DropGap(int containerId, int index, bool horizontal = false)
        {
            ContainerId = containerId;
            Index = index;
            this.horizontal = horizontal;
            Dock = DockStyle.Top;
            Margin = Padding.Empty;
        }

        internal int ContainerId { get; }
        internal int Index { get; }

        internal void Highlight(bool value)
        {
            highlighted = value;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (highlighted)
            {
                using var pen = new Pen(PreviewAccent, LogicalToDeviceUnits(2));
                if (horizontal)
                    e.Graphics.DrawLine(pen, Width / 2, 0, Width / 2, Height);
                else
                    e.Graphics.DrawLine(pen, 0, Height / 2, Width, Height / 2);
            }
        }
    }

    private sealed class PreviewButton : SpacedPreviewButton
    {
        internal PreviewButton() => SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);

        internal event Action? Activated;

        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Activated?.Invoke();
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
                Activated?.Invoke();
        }
    }
}
