using System.Globalization;

namespace ArcticC.Ide;

internal sealed class LineNumberGutter : Control
{
    private const int MarkerWidth = 26;
    private const TextFormatFlags NumberFormat = TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
        TextFormatFlags.PreserveGraphicsClipping;

    private readonly SyntaxEditor _editor;
    private readonly SolidBrush _caretBackground = new(Color.FromArgb(0x24, 0x36, 0x4C));
    private readonly SolidBrush _executionBackground = new(Color.FromArgb(0x24, 0x45, 0x3D));
    private readonly SolidBrush _breakpointMarker = new(Color.FromArgb(0xFF, 0x7B, 0x87));
    private readonly SolidBrush _executionMarker = new(Color.FromArgb(0x85, 0xDB, 0xC1));
    private readonly Pen _separator = new(Color.FromArgb(0x2A, 0x38, 0x4C));
    private IReadOnlySet<int> _breakpoints = new HashSet<int>();
    private int? _executionLine;
    private int _measuredDigits;

    internal LineNumberGutter(SyntaxEditor editor)
    {
        _editor = editor;
        AccessibleName = "Številke vrstic";
        AccessibleDescription = "Klik levo od številke vrstice preklopi prekinitveno točko.";
        BackColor = Color.FromArgb(0x15, 0x1D, 0x2A);
        ForeColor = Color.FromArgb(0x84, 0x99, 0xB2);
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Width = 42 + MarkerWidth;

        _editor.ViewportPainted += InvalidateGutter;
        _editor.SelectionChanged += InvalidateGutter;
        _editor.TextChanged += UpdateLineCount;
        _editor.HandleCreated += UpdateLineCount;
        _editor.FontChanged += ResetWidth;
    }

    internal event Action<int>? BreakpointClicked;

    internal void SetDebugLines(IReadOnlySet<int> breakpoints, int? executionLine)
    {
        _breakpoints = breakpoints;
        _executionLine = executionLine;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_editor.IsHandleCreated || _editor.IsDisposed || ClientSize.Width == 0)
            return;

        int caretLine = _editor.GetLineFromCharIndex(_editor.SelectionStart) + 1;
        int bottom = ViewportBottom;
        int rightPadding = LogicalToDeviceUnits(8);
        int markerRadius = LogicalToDeviceUnits(4);
        int breakpointX = LogicalToDeviceUnits(8);
        int executionX = LogicalToDeviceUnits(19);

        e.Graphics.SetClip(new Rectangle(0, 0, ClientSize.Width, bottom),
            System.Drawing.Drawing2D.CombineMode.Intersect);
        foreach (var (line, y, height) in VisibleLines())
        {
            bool isCaretLine = line == caretLine;
            bool isExecutionLine = line == _executionLine;
            if (isExecutionLine)
                e.Graphics.FillRectangle(_executionBackground, 0, y, ClientSize.Width, height);
            else if (isCaretLine)
                e.Graphics.FillRectangle(_caretBackground, 0, y, ClientSize.Width, height);

            int centerY = y + height / 2;
            if (_breakpoints.Contains(line))
                e.Graphics.FillEllipse(_breakpointMarker, breakpointX - markerRadius, centerY - markerRadius,
                    markerRadius * 2, markerRadius * 2);
            if (isExecutionLine)
            {
                Point[] arrow =
                [
                    new Point(executionX - markerRadius, centerY - markerRadius),
                    new Point(executionX + markerRadius, centerY),
                    new Point(executionX - markerRadius, centerY + markerRadius),
                ];
                e.Graphics.FillPolygon(_executionMarker, arrow);
            }

            TextRenderer.DrawText(e.Graphics, line.ToString(CultureInfo.InvariantCulture), _editor.Font,
                new Rectangle(0, y, ClientSize.Width - rightPadding, height),
                isCaretLine || isExecutionLine ? _editor.ForeColor : ForeColor, NumberFormat);
        }

        e.Graphics.DrawLine(_separator, ClientSize.Width - 1, 0, ClientSize.Width - 1, bottom);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.X >= LogicalToDeviceUnits(MarkerWidth) ||
            e.Y < 0 || e.Y >= ViewportBottom || !_editor.IsHandleCreated || _editor.IsDisposed)
            return;

        foreach (var (line, y, height) in VisibleLines())
        {
            if (e.Y >= y && e.Y < y + height)
            {
                BreakpointClicked?.Invoke(line);
                return;
            }
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ResetWidth(this, e);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ResetWidth(this, e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _editor.ViewportPainted -= InvalidateGutter;
            _editor.SelectionChanged -= InvalidateGutter;
            _editor.TextChanged -= UpdateLineCount;
            _editor.HandleCreated -= UpdateLineCount;
            _editor.FontChanged -= ResetWidth;
            _caretBackground.Dispose();
            _executionBackground.Dispose();
            _breakpointMarker.Dispose();
            _executionMarker.Dispose();
            _separator.Dispose();
        }

        base.Dispose(disposing);
    }

    private void InvalidateGutter(object? sender, EventArgs e) => Invalidate();

    private int ViewportBottom => Math.Min(ClientSize.Height, _editor.ClientSize.Height);

    private IEnumerable<(int Line, int Y, int Height)> VisibleLines()
    {
        int lineCount = _editor.LineCount;
        int firstLine = _editor.FirstVisibleLine;
        int fontHeight = _editor.Font.Height;
        int bottom = ViewportBottom;
        int y = _editor.GetLineTop(firstLine) ?? 0;

        for (int line = firstLine; line < lineCount && y < bottom; line++)
        {
            int nextY = line + 1 < lineCount ? _editor.GetLineTop(line + 1) ?? y + fontHeight : y + fontHeight;
            if (nextY <= y)
                nextY = y + fontHeight;

            yield return (line + 1, y, nextY - y);
            y = nextY;
        }
    }

    private void ResetWidth(object? sender, EventArgs e)
    {
        _measuredDigits = 0;
        UpdateLineCount(sender, e);
    }

    private void UpdateLineCount(object? sender, EventArgs e)
    {
        if (IsHandleCreated && _editor.IsHandleCreated && !_editor.IsDisposed)
        {
            int digits = Math.Max(3, _editor.LineCount.ToString(CultureInfo.InvariantCulture).Length);
            if (digits != _measuredDigits)
            {
                using Graphics graphics = CreateGraphics();
                int textWidth = TextRenderer.MeasureText(graphics, new string('0', digits), _editor.Font,
                    Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
                _measuredDigits = digits;
                Width = textWidth + LogicalToDeviceUnits(MarkerWidth + 16);
            }
        }

        Invalidate();
    }
}
