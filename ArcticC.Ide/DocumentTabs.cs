namespace ArcticC.Ide;

internal sealed class DocumentTabs : TabControl
{
    private const int WmLeftButtonDown = 0x0201;
    private const int WmLeftButtonUp = 0x0202;
    private const int WmCaptureChanged = 0x0215;

    private readonly Color canvas;
    private readonly Color panelColor;
    private readonly Color textColor;
    private readonly Color mutedText;
    private readonly Color accent;
    private readonly Color border;
    private TabPage? hoveredClose;
    private TabPage? pressedClose;

    internal DocumentTabs(Color canvas, Color panelColor, Color textColor, Color mutedText, Color accent, Color border)
    {
        this.canvas = canvas;
        this.panelColor = panelColor;
        this.textColor = textColor;
        this.mutedText = mutedText;
        this.accent = accent;
        this.border = border;
        AccessibleName = "Odprte datoteke";
        Dock = DockStyle.Fill;
        Margin = new Padding(0);
        // Keep the native tab layout and navigation, while painting the entire
        // surface so the unoccupied strip and page border match the editor.
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SizeMode = TabSizeMode.Fixed;
        ShowToolTips = true;
        SetHeaderSize();
    }

    internal event Action<TabPage>? CloseRequested;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetHeaderSize();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        SetHeaderSize();
    }

    private void SetHeaderSize() => ItemSize = new(LogicalToDeviceUnits(152), LogicalToDeviceUnits(32));

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var fill = new SolidBrush(canvas);
        e.Graphics.FillRectangle(fill, e.ClipRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int selected = SelectedIndex;
        for (int index = 0; index < TabCount; index++)
        {
            if (index != selected)
                DrawTabIfVisible(e, index, selected: false);
        }
        if (selected >= 0)
            DrawTabIfVisible(e, selected, selected: true);
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        Invalidate();
    }

    private void DrawTabIfVisible(PaintEventArgs e, int index, bool selected)
    {
        Rectangle bounds = GetTabRect(index);
        if (!bounds.IntersectsWith(e.ClipRectangle))
            return;

        TabPage page = TabPages[index];
        Rectangle close = CloseBounds(bounds);
        using var fill = new SolidBrush(selected ? panelColor : canvas);
        using var line = new Pen(border);
        e.Graphics.FillRectangle(fill, bounds);
        e.Graphics.DrawLine(line, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);

        int spacing = LogicalToDeviceUnits(7);
        bool dirty = page.Text.EndsWith(" *", StringComparison.Ordinal);
        int dirtyWidth = dirty ? LogicalToDeviceUnits(13) : 0;
        Rectangle title = Rectangle.FromLTRB(bounds.Left + spacing, bounds.Top,
            close.Left - spacing - dirtyWidth, bounds.Bottom);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
        TextRenderer.DrawText(e.Graphics, dirty ? page.Text[..^2] : page.Text, Font, title,
            selected ? textColor : mutedText, flags | TextFormatFlags.EndEllipsis);

        if (dirty)
        {
            var marker = new Rectangle(title.Right, title.Top, dirtyWidth, title.Height);
            TextRenderer.DrawText(e.Graphics, "*", Font, marker, accent, flags | TextFormatFlags.HorizontalCenter);
        }

        bool closeHighlighted = ReferenceEquals(page, hoveredClose) || ReferenceEquals(page, pressedClose);
        if (closeHighlighted)
        {
            using var hover = new SolidBrush(border);
            e.Graphics.FillRectangle(hover, close);
        }
        TextRenderer.DrawText(e.Graphics, "×", Font, close,
            closeHighlighted || selected ? textColor : mutedText, flags | TextFormatFlags.HorizontalCenter);

        if (selected)
        {
            int height = LogicalToDeviceUnits(2);
            using var underline = new SolidBrush(accent);
            e.Graphics.FillRectangle(underline, bounds.Left, bounds.Bottom - height, bounds.Width, height);
            if (Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -2, -2), textColor, panelColor);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHoveredClose(CloseAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHoveredClose(null);
    }

    protected override void WndProc(ref Message message)
    {
        switch (message.Msg)
        {
            case WmLeftButtonDown when CloseAt(MousePositionFromMessage(message.LParam)) is { } hit:
                // Prevent the native control from selecting an inactive tab before it is closed.
                pressedClose = hit;
                Capture = true;
                Invalidate();
                return;

            case WmLeftButtonUp when pressedClose is { } pressed:
                pressedClose = null;
                Capture = false;
                TabPage? released = CloseAt(MousePositionFromMessage(message.LParam));
                SetHoveredClose(released);
                Invalidate();
                if (ReferenceEquals(released, pressed))
                    CloseRequested?.Invoke(pressed);
                return;

            case WmCaptureChanged when pressedClose is not null:
                pressedClose = null;
                Invalidate();
                break;
        }

        base.WndProc(ref message);
    }

    private void SetHoveredClose(TabPage? page)
    {
        if (ReferenceEquals(hoveredClose, page))
            return;

        hoveredClose = page;
        Invalidate();
    }

    private TabPage? CloseAt(Point point)
    {
        if (!Enabled || !ClientRectangle.Contains(point))
            return null;

        for (int index = 0; index < TabCount; index++)
        {
            if (CloseBounds(GetTabRect(index)).Contains(point))
                return TabPages[index];
        }
        return null;
    }

    private Rectangle CloseBounds(Rectangle tab)
    {
        int size = LogicalToDeviceUnits(20);
        int right = tab.Right - LogicalToDeviceUnits(4);
        return new Rectangle(right - size, tab.Top + (tab.Height - size) / 2, size, size);
    }

    private static Point MousePositionFromMessage(nint coordinates) =>
        new(unchecked((short)coordinates), unchecked((short)(coordinates >> 16)));
}
