using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ArcticC.Ide;

internal enum IdeIcon
{
    NewFile, OpenFile, Save, Run, Stop, Browser, Debug, Continue, Build, SystemImage, Package,
    Explorer, Project, Refresh, Designer, Xml, ConvertToForm, ConvertToWindow, Step, Close, Memory, Search,
    Commands, NewFolder, Cut, Copy, Paste, Rename, Trash, Download, Upload, ColorPicker, RunFile, Definition, NavigateBack,
    Problems, Tests, PreviewStatus, Pause, Capture, SafeRun,
}

internal sealed class IdeIconButton : Button
{
    private const int IconSize = 20;
    private Bitmap? glyph;
    private IdeIcon icon;

    internal IdeIconButton(IdeIcon icon)
    {
        this.icon = icon;
        TextImageRelation = TextImageRelation.ImageBeforeText;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal IdeIcon Icon
    {
        get => icon;
        set
        {
            if (icon == value)
                return;
            icon = value;
            UpdateGlyph();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateGlyph();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateGlyph();
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        UpdateGlyph();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Image = null;
            glyph?.Dispose();
            glyph = null;
        }
        base.Dispose(disposing);
    }

    private void UpdateGlyph()
    {
        if (!IsHandleCreated || IsDisposed || Disposing)
            return;

        Bitmap image = CreateImage(icon, LogicalToDeviceUnits(IconSize), ForeColor);
        Bitmap? old = glyph;
        glyph = image;
        Image = image;
        old?.Dispose();
    }

    internal static Bitmap CreateImage(IdeIcon icon, int size, Color color)
    {
        var image = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (Graphics graphics = Graphics.FromImage(image))
        using (var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var brush = new SolidBrush(color))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.ScaleTransform(size / 24f, size / 24f);
            DrawGlyph(icon, graphics, pen, brush);
        }
        return image;
    }

    private static void DrawGlyph(IdeIcon icon, Graphics graphics, Pen pen, Brush brush)
    {
        switch (icon)
        {
            case IdeIcon.NewFile:
                DrawLines((5, 21), (5, 3), (14, 3), (19, 8), (19, 21), (5, 21));
                DrawLines((14, 3), (14, 8), (19, 8));
                graphics.DrawLine(pen, 9, 14, 15, 14);
                graphics.DrawLine(pen, 12, 11, 12, 17);
                break;
            case IdeIcon.OpenFile:
                DrawLines((3, 18), (3, 6), (9, 6), (11, 8), (19, 8), (19, 10.5f));
                DrawLines((3, 18), (6.6f, 11), (22, 11), (18.2f, 18), (3, 18));
                break;
            case IdeIcon.Save:
                DrawLines((4, 4), (17, 4), (20, 7), (20, 20), (4, 20), (4, 4));
                DrawLines((8, 4), (8, 9), (16, 9), (16, 4));
                DrawLines((7, 20), (7, 13), (17, 13), (17, 20));
                break;
            case IdeIcon.Run:
                DrawTriangle(7, 19);
                break;
            case IdeIcon.RunFile:
                DrawLines((5, 21), (5, 3), (14, 3), (19, 8), (19, 21), (5, 21));
                DrawLines((14, 3), (14, 8), (19, 8));
                graphics.FillPolygon(brush, [new PointF(10, 10), new PointF(16, 14), new PointF(10, 18)]);
                break;
            case IdeIcon.SafeRun:
                DrawLines((12, 2), (21, 6), (19, 15), (16, 19), (12, 22), (8, 19), (5, 15), (3, 6), (12, 2));
                graphics.FillPolygon(brush, [new PointF(10, 7), new PointF(16, 11), new PointF(10, 15)]);
                break;
            case IdeIcon.Definition:
                DrawLines((13, 4), (20, 4), (20, 20), (13, 20));
                graphics.DrawLine(pen, 4, 12, 16, 12);
                DrawLines((12, 8), (16, 12), (12, 16));
                break;
            case IdeIcon.NavigateBack:
                graphics.DrawLine(pen, 5, 12, 20, 12);
                DrawLines((10, 7), (5, 12), (10, 17));
                break;
            case IdeIcon.Problems:
                DrawLines((12, 4), (21, 20), (3, 20), (12, 4));
                graphics.DrawLine(pen, 12, 10, 12, 14);
                graphics.FillEllipse(brush, 11, 16, 2, 2);
                break;
            case IdeIcon.Tests:
                DrawLines((9, 4), (15, 4));
                DrawLines((10, 4), (10, 10), (5, 18), (6.5f, 20), (17.5f, 20), (19, 18), (14, 10), (14, 4));
                graphics.DrawLine(pen, 8, 14, 16, 14);
                break;
            case IdeIcon.Stop:
                graphics.FillRectangle(brush, 6, 6, 12, 12);
                break;
            case IdeIcon.Pause:
                graphics.FillRectangle(brush, 6, 5, 4, 14);
                graphics.FillRectangle(brush, 14, 5, 4, 14);
                break;
            case IdeIcon.Capture:
                DrawLines((3, 8), (7.5f, 8), (9, 5), (15, 5), (16.5f, 8), (21, 8), (21, 19), (3, 19), (3, 8));
                graphics.DrawEllipse(pen, 9, 10, 6, 6);
                break;
            case IdeIcon.Browser:
                graphics.DrawRectangle(pen, 3, 4, 18, 16);
                graphics.DrawLine(pen, 3, 8.5f, 21, 8.5f);
                graphics.FillEllipse(brush, 5.2f, 5.4f, 1.7f, 1.7f);
                graphics.FillEllipse(brush, 8.2f, 5.4f, 1.7f, 1.7f);
                DrawLines((10, 12), (15.5f, 12), (15.5f, 17));
                graphics.DrawLine(pen, 15.5f, 12, 9, 17.5f);
                break;
            case IdeIcon.PreviewStatus:
                graphics.DrawRectangle(pen, 3, 5, 18, 14);
                DrawLines((5, 12), (9, 12), (11, 8), (14, 15), (16, 12), (19, 12));
                break;
            case IdeIcon.Debug:
                graphics.DrawEllipse(pen, 7, 7, 10, 13);
                graphics.DrawLine(pen, 12, 10, 12, 19.5f);
                DrawLines((8, 4), (10, 7.5f));
                DrawLines((16, 4), (14, 7.5f));
                DrawLines((3, 8), (7, 10));
                DrawLines((21, 8), (17, 10));
                graphics.DrawLine(pen, 3, 13, 7, 13);
                graphics.DrawLine(pen, 17, 13, 21, 13);
                DrawLines((3, 19), (7.5f, 16));
                DrawLines((21, 19), (16.5f, 16));
                break;
            case IdeIcon.Continue:
                graphics.FillRectangle(brush, 4.5f, 6, 2.2f, 12);
                DrawTriangle(9.5f, 20.5f);
                break;
            case IdeIcon.Build:
                DrawLines((16, 11), (10, 17), (8.5f, 20), (5.5f, 20), (4, 18), (5, 15), (8, 14), (13, 9));
                DrawLines((10, 6), (13.5f, 3.5f), (17, 3.5f), (21, 7.5f), (18, 10.5f), (16.5f, 9),
                    (14.5f, 11), (10, 6));
                break;
            case IdeIcon.SystemImage:
                graphics.DrawRectangle(pen, 4, 4, 16, 12);
                graphics.DrawLine(pen, 12, 16, 12, 20);
                graphics.DrawLine(pen, 8, 20, 16, 20);
                DrawLines((9, 10), (12, 13), (15, 10));
                graphics.DrawLine(pen, 12, 6.5f, 12, 13);
                break;
            case IdeIcon.Package:
                DrawLines((12, 3), (20.5f, 7.5f), (20.5f, 16.5f), (12, 21), (3.5f, 16.5f), (3.5f, 7.5f), (12, 3));
                DrawLines((3.5f, 7.5f), (12, 12), (20.5f, 7.5f));
                graphics.DrawLine(pen, 12, 12, 12, 21);
                graphics.DrawLine(pen, 8, 5.1f, 16.3f, 9.7f);
                break;
            case IdeIcon.Explorer:
                graphics.DrawRectangle(pen, 3, 4, 18, 16);
                graphics.DrawLine(pen, 8, 4, 8, 20);
                DrawLines((11, 8), (17.5f, 8));
                DrawLines((13, 12), (17.5f, 12));
                DrawLines((13, 16), (17.5f, 16));
                break;
            case IdeIcon.Project:
                DrawLines((3, 19), (3, 5), (9, 5), (11, 7), (21, 7), (21, 19), (3, 19));
                DrawLines((9, 10.5f), (6.5f, 13), (9, 15.5f));
                DrawLines((15, 10.5f), (17.5f, 13), (15, 15.5f));
                break;
            case IdeIcon.Refresh:
                graphics.DrawArc(pen, 4.5f, 4.5f, 15, 15, 35, 285);
                DrawLines((15, 7.5f), (19.5f, 7.5f), (19.5f, 3));
                break;
            case IdeIcon.Designer:
                graphics.DrawRectangle(pen, 3.5f, 4, 17, 16);
                graphics.DrawLine(pen, 3.5f, 8, 20.5f, 8);
                graphics.DrawRectangle(pen, 6, 11, 6, 6);
                graphics.DrawLine(pen, 15, 12, 18, 12);
                graphics.DrawLine(pen, 15, 16, 18, 16);
                break;
            case IdeIcon.Xml:
                DrawLines((8, 7), (3, 12), (8, 17));
                DrawLines((16, 7), (21, 12), (16, 17));
                graphics.DrawLine(pen, 14, 5, 10, 19);
                break;
            case IdeIcon.ConvertToForm:
                graphics.DrawRectangle(pen, 3.5f, 4, 17, 16);
                graphics.DrawLine(pen, 3.5f, 8, 20.5f, 8);
                DrawLines((8, 13), (12, 17), (16, 13));
                graphics.DrawLine(pen, 12, 11, 12, 17);
                break;
            case IdeIcon.ConvertToWindow:
                graphics.DrawRectangle(pen, 3.5f, 4, 17, 16);
                DrawLines((8, 12), (12, 8), (16, 12));
                graphics.DrawLine(pen, 12, 8, 12, 16);
                break;
            case IdeIcon.Step:
                DrawTriangle(4, 15);
                graphics.FillRectangle(brush, 17, 6, 2.2f, 12);
                break;
            case IdeIcon.Close:
                graphics.DrawLine(pen, 6, 6, 18, 18);
                graphics.DrawLine(pen, 18, 6, 6, 18);
                break;
            case IdeIcon.Memory:
                graphics.DrawRectangle(pen, 5, 6, 14, 12);
                graphics.DrawRectangle(pen, 9, 9, 6, 6);
                for (int x = 8; x <= 16; x += 4)
                {
                    graphics.DrawLine(pen, x, 3, x, 6);
                    graphics.DrawLine(pen, x, 18, x, 21);
                }
                break;
            case IdeIcon.Search:
                graphics.DrawEllipse(pen, 4, 4, 11.5f, 11.5f);
                graphics.DrawLine(pen, 14, 14, 20.5f, 20.5f);
                break;
            case IdeIcon.Commands:
                graphics.DrawRectangle(pen, 3.5f, 4.5f, 17, 15);
                DrawLines((7, 9), (10, 12), (7, 15));
                graphics.DrawLine(pen, 12, 15, 17, 15);
                break;
            case IdeIcon.ColorPicker:
                graphics.DrawPolygon(pen, [new PointF(6, 14), new PointF(15, 5), new PointF(19, 9),
                    new PointF(10, 18), new PointF(5, 19)]);
                graphics.DrawLine(pen, 12, 8, 16, 12);
                break;
            case IdeIcon.NewFolder:
                DrawLines((3, 19), (3, 5), (9, 5), (11, 7), (21, 7), (21, 19), (3, 19));
                graphics.DrawLine(pen, 9, 13, 15, 13);
                graphics.DrawLine(pen, 12, 10, 12, 16);
                break;
            case IdeIcon.Cut:
                graphics.DrawEllipse(pen, 3, 14, 6, 6);
                graphics.DrawEllipse(pen, 15, 14, 6, 6);
                graphics.DrawLine(pen, 8, 15, 18, 4);
                graphics.DrawLine(pen, 16, 15, 6, 4);
                break;
            case IdeIcon.Copy:
                graphics.DrawRectangle(pen, 8, 8, 12, 13);
                DrawLines((4, 16), (4, 4), (15, 4), (15, 7));
                break;
            case IdeIcon.Paste:
                DrawLines((8, 6), (5, 6), (5, 21), (19, 21), (19, 6), (16, 6));
                graphics.DrawRectangle(pen, 8, 3, 8, 6);
                graphics.DrawLine(pen, 8, 13, 16, 13);
                graphics.DrawLine(pen, 8, 17, 14, 17);
                break;
            case IdeIcon.Rename:
                DrawLines((4, 20), (5, 15), (16, 4), (20, 8), (9, 19), (4, 20));
                DrawLines((13.5f, 6.5f), (17.5f, 10.5f));
                break;
            case IdeIcon.Trash:
                DrawLines((6, 8), (7, 21), (17, 21), (18, 8));
                DrawLines((4, 7), (20, 7));
                DrawLines((9, 7), (9, 4), (15, 4), (15, 7));
                graphics.DrawLine(pen, 10, 11, 10, 17);
                graphics.DrawLine(pen, 14, 11, 14, 17);
                break;
            case IdeIcon.Download:
            case IdeIcon.Upload:
                DrawLines((4, 15), (4, 20), (20, 20), (20, 15));
                graphics.DrawLine(pen, 12, 3, 12, 15);
                if (icon == IdeIcon.Download)
                    DrawLines((8, 11), (12, 15), (16, 11));
                else
                    DrawLines((8, 7), (12, 3), (16, 7));
                break;
        }

        void DrawLines(params (float X, float Y)[] coordinates) =>
            graphics.DrawLines(pen, Array.ConvertAll(coordinates, point => new PointF(point.X, point.Y)));

        void DrawTriangle(float left, float right) =>
            graphics.FillPolygon(brush, new PointF[] { new(left, 5.5f), new(right, 12), new(left, 18.5f) });
    }
}
