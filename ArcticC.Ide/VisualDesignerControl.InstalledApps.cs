using System.Runtime.InteropServices;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal sealed partial class VisualDesignerControl
{
    private Control BuildInstalledAppsPreview(VisualDesignNode node, int letterSpacing)
    {
        var preview = new Panel
        {
            AccessibleName = "Nameščene aplikacije",
            BackColor = PreviewColor(node.Background, Color.FromArgb(23, 44, 66)),
            ForeColor = PreviewColor(node.Foreground, Color.FromArgb(229, 240, 246)),
        };
        int defaultWidth = Math.Clamp((root?.Width ?? 520) - 40, 470, 740);
        SetWidgetSize(preview, node.Width ?? defaultWidth, node.Height ?? 336);
        preview.Paint += (_, args) =>
        {
            const string caption = "Paketi se prikažejo v ArcticC OS.";
            var origin = new Point(Scale(18), Scale(22));
            if (letterSpacing == 0)
                TextRenderer.DrawText(args.Graphics, caption, preview.Font, origin, preview.ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
            else
                DrawSpacedText(args.Graphics, caption, preview.Font, preview.ForeColor, Scale(letterSpacing),
                    Rectangle.FromLTRB(origin.X, origin.Y, preview.ClientSize.Width, preview.ClientSize.Height),
                    ContentAlignment.TopLeft, ellipsis: true);
        };

        Label previous = MakeAction("Prejšnja", "action-back.png");
        Label next = MakeAction("Naslednja", "action-next.png");
        Label launch = MakeAction("Zaženi", "action-launch.png");
        Label remove = MakeAction("Odstrani", "action-remove.png");
        preview.Controls.AddRange([previous, next, launch, remove]);
        preview.Resize += (_, _) => PlaceActions();
        PlaceActions();
        RegisterWidgetSelection(node, preview, previous, next, launch, remove);
        return preview;

        Label MakeAction(string caption, string asset)
        {
            var action = new Label
            {
                AccessibleName = caption,
                Text = caption,
                BackColor = Color.FromArgb(38, 62, 80),
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                ImageAlign = ContentAlignment.MiddleCenter,
            };
            if (LoadInstalledAppsActionIcon(asset) is { } icon)
            {
                action.Text = string.Empty;
                action.Image = icon;
                action.Disposed += (_, _) => icon.Dispose();
            }
            buttonImageTooltip.SetToolTip(action, caption);
            return action;
        }

        void PlaceActions()
        {
            int top = preview.ClientSize.Height - Scale(49);
            int width = preview.ClientSize.Width;
            int height = Scale(36);
            previous.SetBounds(Scale(12), top, Scale(112), height);
            next.SetBounds(Scale(132), top, Scale(112), height);
            launch.SetBounds(width - Scale(224), top, Scale(96), height);
            remove.SetBounds(width - Scale(120), top, Scale(108), height);
        }
    }

    private Bitmap? LoadInstalledAppsActionIcon(string asset)
    {
        using Stream? stream = typeof(BootPng).Assembly.GetManifestResourceStream($"ArcticC.SystemTemplate.icons.{asset}");
        if (stream is null)
            return null;

        try
        {
            using Image source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
            return new Bitmap(source, Scale(24), Scale(24));
        }
        catch (Exception exception) when (exception is ArgumentException or ExternalException)
        {
            return null;
        }
    }
}
