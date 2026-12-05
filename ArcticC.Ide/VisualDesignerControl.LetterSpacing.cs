using System.Drawing.Drawing2D;
using System.Globalization;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private sealed class SpacedPreviewLabel(int spacing) : Label
    {
        internal event PaintEventHandler? OverlayPaint;

        public override Size GetPreferredSize(Size proposedSize)
        {
            using Graphics graphics = CreateGraphics();
            int proposedWidth = proposedSize.Width > 0 ? proposedSize.Width : MaximumSize.Width;
            int width = proposedWidth > 0 ? Math.Max(1, proposedWidth - Padding.Horizontal) : int.MaxValue;
            Size size = MeasureSpacedText(graphics, Text, Font, spacing, width);
            return new Size(
                Fit(size.Width + Padding.Horizontal, MinimumSize.Width, MaximumSize.Width),
                Fit(size.Height + Padding.Vertical, MinimumSize.Height, MaximumSize.Height));

            static int Fit(int size, int min, int max) => Math.Clamp(size, min, max == 0 ? int.MaxValue : max);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle bounds = Rectangle.FromLTRB(Padding.Left, Padding.Top,
                ClientSize.Width - Padding.Right, ClientSize.Height - Padding.Bottom);
            DrawSpacedText(e.Graphics, Text, Font, ForeColor, spacing, bounds, TextAlign, AutoEllipsis);
            OverlayPaint?.Invoke(this, e);
        }
    }

    private class SpacedPreviewButton : Button
    {
        private string? spacedCaption;
        private int captionSpacing;

        internal void SetPreviewLetterSpacing(int spacing)
        {
            if (spacing == 0 || Text.Length == 0)
                return;

            spacedCaption = Text;
            captionSpacing = spacing;
            Text = string.Empty;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size frame = base.GetPreferredSize(proposedSize);
            if (spacedCaption is null)
                return frame;

            using Graphics graphics = CreateGraphics();
            Size textSize = MeasureSpacedText(graphics, spacedCaption, Font, captionSpacing, int.MaxValue);
            int width = Math.Max(frame.Width, textSize.Width + Padding.Horizontal + ImageInset + 6);
            if (MaximumSize.Width > 0)
                width = Math.Min(width, MaximumSize.Width);
            return new Size(width, Math.Max(frame.Height, textSize.Height + Padding.Vertical));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (spacedCaption is null)
                return;

            Rectangle bounds = Rectangle.FromLTRB(Padding.Left + ImageInset + 3, Padding.Top,
                ClientSize.Width - Padding.Right - 3, ClientSize.Height - Padding.Bottom);
            DrawSpacedText(e.Graphics, spacedCaption, Font, ForeColor, captionSpacing, bounds, TextAlign, ellipsis: true);
        }

        private int ImageInset => Image is { } icon ? icon.Width + LogicalToDeviceUnits(4) : 0;
    }

    private static Size MeasureSpacedText(Graphics graphics, string text, Font font, int spacing, int width)
    {
        using StringFormat format = CreateSpacingFormat();
        List<SpacedLine> lines = LayoutSpacedText(graphics, text, font, spacing, width, format);
        return new Size((int)Math.Ceiling(lines.Max(line => line.Width)),
            (int)Math.Ceiling(lines.Count * font.GetHeight(graphics)));
    }

    private static void DrawSpacedText(Graphics graphics, string text, Font font, Color color, int spacing,
        Rectangle bounds, ContentAlignment alignment, bool ellipsis)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || text.Length == 0)
            return;

        using StringFormat format = CreateSpacingFormat();
        List<SpacedLine> lines = LayoutSpacedText(graphics, text, font, spacing, ellipsis ? int.MaxValue : bounds.Width, format);
        float lineHeight = font.GetHeight(graphics);
        float height = lines.Count * lineHeight;
        float y = alignment switch
        {
            ContentAlignment.MiddleLeft or ContentAlignment.MiddleCenter or ContentAlignment.MiddleRight => bounds.Top + (bounds.Height - height) / 2,
            ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight => bounds.Bottom - height,
            _ => bounds.Top,
        };
        y = Math.Max(bounds.Top, y);

        GraphicsState saved = graphics.Save();
        try
        {
            graphics.SetClip(bounds, CombineMode.Intersect);
            using var brush = new SolidBrush(color);
            foreach (SpacedLine line in lines)
            {
                if (y >= bounds.Bottom)
                    break;
                if (ellipsis && line.Width > bounds.Width)
                    line.Truncate(new SpacedGlyph("…", graphics.MeasureString("…", font, PointF.Empty, format).Width), spacing, bounds.Width);
                float x = alignment switch
                {
                    ContentAlignment.TopCenter or ContentAlignment.MiddleCenter or ContentAlignment.BottomCenter => bounds.Left + (bounds.Width - line.Width) / 2,
                    ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight => bounds.Right - line.Width,
                    _ => bounds.Left,
                };
                foreach (SpacedGlyph glyph in line.Glyphs)
                {
                    graphics.DrawString(glyph.Text, font, brush, new PointF(x, y), format);
                    x += glyph.Advance(spacing);
                }
                y += lineHeight;
            }
        }
        finally
        {
            graphics.Restore(saved);
        }
    }

    private static StringFormat CreateSpacingFormat()
    {
        StringFormat format = StringFormat.GenericTypographic;
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
        return format;
    }

    private static List<SpacedLine> LayoutSpacedText(Graphics graphics, string text, Font font, int spacing,
        int width, StringFormat format)
    {
        var lines = new List<SpacedLine>();
        foreach (string paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            var line = new SpacedLine();
            lines.Add(line);
            TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(paragraph);
            while (elements.MoveNext())
            {
                string textElement = elements.GetTextElement();
                var glyph = new SpacedGlyph(textElement, graphics.MeasureString(textElement, font, PointF.Empty, format).Width);
                if (line.Glyphs.Count > 0 && line.WidthWith(glyph, spacing) > width)
                {
                    line = new SpacedLine();
                    lines.Add(line);
                }
                line.Add(glyph, spacing);
            }
        }
        return lines;
    }

    private readonly record struct SpacedGlyph(string Text, float Width)
    {
        internal float Advance(int spacing) => Math.Max(0, Width + spacing);
    }

    private sealed class SpacedLine
    {
        internal List<SpacedGlyph> Glyphs { get; } = [];
        internal float Width { get; private set; }

        internal float WidthWith(SpacedGlyph glyph, int spacing) => Glyphs.Count == 0 ? glyph.Width :
            Width - Glyphs[^1].Width + Glyphs[^1].Advance(spacing) + glyph.Width;

        internal void Add(SpacedGlyph glyph, int spacing)
        {
            Width = WidthWith(glyph, spacing);
            Glyphs.Add(glyph);
        }

        internal void Truncate(SpacedGlyph ellipsis, int spacing, int width)
        {
            while (Glyphs.Count != 0 && WidthWith(ellipsis, spacing) > width)
            {
                Width -= Glyphs[^1].Width;
                Glyphs.RemoveAt(Glyphs.Count - 1);
                if (Glyphs.Count != 0)
                    Width += Glyphs[^1].Width - Glyphs[^1].Advance(spacing);
            }
            Add(ellipsis, spacing);
        }
    }
}
