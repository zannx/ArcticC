using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private const TextFormatFlags DesktopShortcutText = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
        TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
        TextFormatFlags.PreserveGraphicsClipping;

    private void AddDesktopShortcutPreview(Control body, VisualDesignNode desktop, VisualDesignNode menu)
    {
        if (!desktop.ShowShortcuts || !desktop.ContextMenu)
            return;

        const int iconSize = 28;
        var shortcuts = new List<(string Caption, Bitmap? Icon)>();
        foreach (VisualDesignNode node in menu.Children)
        {
            if (node.Kind != VisualWidgetKind.Button ||
                (node.OpenLayout is null && (node.Role != VisualWidgetRole.Settings || !terminalAvailable || node.ButtonImage is null)))
                continue;

            bool terminal = node.Role == VisualWidgetRole.Settings || terminalAvailable && terminalLayoutPath is not null &&
                layoutDirectory is { } directory && node.OpenLayout is { } route &&
                VisualMarkup.TryResolveApplicationLayoutPath(directory, route, out string? target) &&
                string.Equals(target, terminalLayoutPath, StringComparison.OrdinalIgnoreCase);
            Bitmap? icon = LoadButtonImage(node with { Width = iconSize + 12, Height = iconSize + 8 });
            if (icon is null && LoadInstalledAppsActionIcon(terminal ? "terminal.png" : "apps.png") is { } fallback)
            {
                using (fallback)
                    icon = new Bitmap(fallback, Scale(iconSize), Scale(iconSize));
            }
            shortcuts.Add((node.Text.Replace('\r', ' ').Replace('\n', ' ').Trim(), icon));
        }
        if (shortcuts.Count == 0)
            return;

        var captionFont = new Font(body.Font.FontFamily, 12, FontStyle.Regular, GraphicsUnit.Point);
        body.Paint += PaintShortcuts;
        body.SizeChanged += (_, _) => body.Invalidate();
        body.Disposed += (_, _) =>
        {
            foreach (var (_, icon) in shortcuts)
                icon?.Dispose();
            captionFont.Dispose();
        };

        void PaintShortcuts(object? sender, PaintEventArgs e)
        {
            int margin = Scale(16);
            int gap = Scale(8);
            int width = Scale(104);
            int height = Scale(76);
            int rows = Math.Max(1, (body.Height - 2 * margin + gap) / (height + gap));
            int iconTop = Scale(3);
            int iconExtent = Scale(iconSize);
            int captionTop = Scale(34);
            int captionInset = Scale(4);

            for (int index = 0; index < shortcuts.Count; index++)
            {
                int x = margin + index / rows * (width + gap);
                int y = margin + index % rows * (height + gap);
                if (x >= body.Width)
                    break;
                if (!e.ClipRectangle.IntersectsWith(new Rectangle(x, y, width, height)))
                    continue;

                (string caption, Bitmap? icon) = shortcuts[index];
                if (icon is not null)
                    e.Graphics.DrawImageUnscaled(icon, x + (width - icon.Width) / 2,
                        y + iconTop + (iconExtent - icon.Height) / 2);

                var captionBounds = new Rectangle(x + captionInset, y + captionTop, width - 2 * captionInset, Scale(20));
                int split = DesktopShortcutCaptionBreak(e.Graphics, captionFont, caption, captionBounds.Width);
                DrawCaptionLine(caption[..split], captionBounds);
                if (split < caption.Length)
                {
                    captionBounds.Offset(0, Scale(17));
                    DrawCaptionLine(caption[split..].TrimStart(), captionBounds);
                }
            }

            void DrawCaptionLine(string line, Rectangle bounds)
            {
                var shadowBounds = bounds;
                shadowBounds.Offset(Scale(1), Scale(1));
                TextRenderer.DrawText(e.Graphics, line, captionFont, shadowBounds, Color.FromArgb(0x11, 0x1A, 0x22), DesktopShortcutText);
                TextRenderer.DrawText(e.Graphics, line, captionFont, bounds, Color.FromArgb(0xF2, 0xF9, 0xFB), DesktopShortcutText);
            }
        }
    }

    private static int DesktopShortcutCaptionBreak(Graphics graphics, Font font, string caption, int width)
    {
        const TextFormatFlags measure = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        if (TextRenderer.MeasureText(graphics, caption, font, Size.Empty, measure).Width <= width)
            return caption.Length;

        int fitted = 0;
        int wordEnd = 0;
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(caption);
        while (elements.MoveNext())
        {
            int index = elements.ElementIndex;
            int end = index + elements.GetTextElement().Length;
            if (char.IsWhiteSpace(caption[index]))
                wordEnd = index;
            if (TextRenderer.MeasureText(graphics, caption[..end], font, Size.Empty, measure).Width > width)
                break;
            fitted = end;
        }

        return wordEnd > 0 ? wordEnd : fitted > 0 ? fitted : caption.Length;
    }
}
