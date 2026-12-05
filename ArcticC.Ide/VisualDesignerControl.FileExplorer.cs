using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private Control BuildFileExplorerPreview(VisualDesignNode node)
    {
        var preview = new Panel
        {
            AccessibleName = "Raziskovalec datotek",
            BackColor = PreviewColor(node.Background, Color.FromArgb(23, 44, 66)),
            ForeColor = PreviewColor(node.Foreground, Color.FromArgb(229, 240, 246)),
        };
        int defaultWidth = Math.Clamp((root?.Width ?? 520) - 40, 720, 880);
        SetWidgetSize(preview, node.Width ?? defaultWidth, node.Height ?? 446);
        preview.Paint += (_, args) =>
        {
            int margin = Scale(12);
            int width = preview.ClientSize.Width - 2 * margin;
            int height = preview.ClientSize.Height - Scale(64);
            if (width <= 0 || height <= 0)
                return;

            int divider = margin + width / 3;
            int top = Scale(48);
            using var tree = new SolidBrush(Color.FromArgb(18, 38, 57));
            using var contents = new SolidBrush(Color.FromArgb(31, 57, 79));
            args.Graphics.FillRectangle(tree, margin, top, divider - margin, height);
            args.Graphics.FillRectangle(contents, divider, top, width - (divider - margin), height);

            Draw("C:/", margin, Scale(15), width);
            Draw("Mape", margin + Scale(8), top + Scale(8), divider - margin - Scale(12));
            Draw("Vsebina", divider + Scale(12), top + Scale(8), width - (divider - margin) - Scale(16));
            Draw("▾  C:/", margin + Scale(8), top + Scale(36), divider - margin - Scale(12));
            Draw("    uporabniki", margin + Scale(8), top + Scale(64), divider - margin - Scale(12));
            Draw("sistem", divider + Scale(12), top + Scale(36), width - (divider - margin) - Scale(16));
            Draw("uporabniki", divider + Scale(12), top + Scale(64), width - (divider - margin) - Scale(16));

            void Draw(string value, int x, int y, int textWidth) =>
                TextRenderer.DrawText(args.Graphics, value, preview.Font, new Rectangle(x, y, Math.Max(0, textWidth), Scale(22)),
                    preview.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        preview.Resize += (_, _) => preview.Invalidate();
        RegisterWidgetSelection(node, preview);
        return preview;
    }
}
