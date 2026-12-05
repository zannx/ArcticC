using System.Buffers.Binary;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    internal sealed record DesktopWallpaper(int Width, int Height, byte[] Pixels, bool Stretch = false)
    {
        internal const string PayloadFile = "desktop-wallpaper.rgb565";
        private const int MaximumWidth = 1024;
        private const int MaximumHeight = 768;

        internal static DesktopWallpaper Load(string path, int background) => Pack(BootPng.Load(path), background);

        internal static DesktopWallpaper Pack(BootPng source, int background, bool stretch = false)
        {
            double scale = Math.Min(1, Math.Min((double)MaximumWidth / source.Width, (double)MaximumHeight / source.Height));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            var pixels = new byte[width * height * sizeof(ushort)];
            int baseRed = (background >> 16) & 255;
            int baseGreen = (background >> 8) & 255;
            int baseBlue = background & 255;

            // Average source pixels during downsampling, compositing transparent pixels onto the project color.
            for (int y = 0; y < height; y++)
            {
                int top = y * source.Height / height;
                int bottom = (y + 1) * source.Height / height;
                for (int x = 0; x < width; x++)
                {
                    int left = x * source.Width / width;
                    int right = (x + 1) * source.Width / width;
                    int red = 0;
                    int green = 0;
                    int blue = 0;
                    for (int sourceY = top; sourceY < bottom; sourceY++)
                    {
                        int offset = (sourceY * source.Width + left) * 4;
                        for (int sourceX = left; sourceX < right; sourceX++, offset += 4)
                        {
                            int alpha = source.Pixels[offset + 3];
                            int inverseAlpha = 255 - alpha;
                            red += source.Pixels[offset] * alpha + baseRed * inverseAlpha;
                            green += source.Pixels[offset + 1] * alpha + baseGreen * inverseAlpha;
                            blue += source.Pixels[offset + 2] * alpha + baseBlue * inverseAlpha;
                        }
                    }

                    int divisor = (right - left) * (bottom - top) * 255 * 255;
                    int packedRed = (red * 31 + divisor / 2) / divisor;
                    int packedGreen = (green * 63 + divisor / 2) / divisor;
                    int packedBlue = (blue * 31 + divisor / 2) / divisor;
                    ushort packed = (ushort)((packedRed << 11) | (packedGreen << 5) | packedBlue);
                    BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan((y * width + x) * sizeof(ushort)), packed);
                }
            }

            return new DesktopWallpaper(width, height, pixels, stretch);
        }
    }

    internal DesktopWallpaper? WallpaperImage => desktop?.BackgroundImage;

    private sealed record DesktopWallpaperAnimation(VisualWallpaperAnimation Motion, int CanvasWidth, int CanvasHeight,
        bool Cover, byte[] Pixels);

    internal static IReadOnlyList<string> GetDesktopWallpaperImagePaths(string layoutPath)
    {
        string path = Path.GetFullPath(layoutPath);
        try
        {
            VisualDesignNode root = VisualMarkup.Load(path).Root;
            IEnumerable<string> images = root.WallpaperLayers.Select(layer => layer.Image);
            if (root.BackgroundImage is { } image)
                images = images.Prepend(image);
            if (root.WallpaperAnimation is { } animation)
                images = images.Append(animation.Image);
            return images.Select(name => ResolveDesktopWallpaperImagePath(path, name)).Distinct(ApplicationPathComparer).ToArray();
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    private static string ResolveDesktopWallpaperImagePath(string layoutPath, string name)
    {
        return VisualMarkup.TryResolveWallpaperImagePath(Path.GetDirectoryName(layoutPath)!, name, out string? path) ? path :
            throw new NativeCompilationException($"{layoutPath}: Cannot read wallpaper image '{name}' as a regular PNG or SVG file inside the layout folder.");
    }

    private static bool IsSvgWallpaper(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    private static DesktopWallpaperAnimation? LoadDesktopWallpaperAnimation(string layoutPath, VisualDesignNode root)
    {
        if (root.WallpaperAnimation is not { } animation)
            return null;

        string path = ResolveDesktopWallpaperImagePath(layoutPath, animation.Image);
        BootPng source = IsSvgWallpaper(path)
            ? WallpaperSvg.Load(path, animation.Width, animation.Height)
            : BootPng.Load(path);
        WidgetImage sprite = ScaleWidgetImage(source, animation.Width, animation.Height);
        return new DesktopWallpaperAnimation(animation, root.WallpaperCanvasWidth, root.WallpaperCanvasHeight,
            root.WallpaperCover, sprite.BgraPixels);
    }

    private static string? NativePngCoverImage(VisualDesignNode root) => root.WallpaperCover &&
        root.WallpaperLayers.Count == 0 && root.BackgroundImage is { } name && !IsSvgWallpaper(name) &&
        root.WallpaperCanvasWidth == VisualMarkup.DefaultWallpaperCanvasWidth &&
        root.WallpaperCanvasHeight == VisualMarkup.DefaultWallpaperCanvasHeight ? name : null;

    private static DesktopWallpaper? LoadDesktopWallpaper(string layoutPath, VisualDesignNode root, int background)
    {
        if (NativePngCoverImage(root) is { } name)
            return DesktopWallpaper.Load(ResolveDesktopWallpaperImagePath(layoutPath, name), background);
        return ComposeDesktopWallpaper(layoutPath, root, background) is { } source
            ? DesktopWallpaper.Pack(source, background, stretch: !root.WallpaperCover)
            : null;
    }

    internal static BootPng? LoadDesktopWallpaperPreview(string layoutPath, VisualDesignNode root)
    {
        layoutPath = Path.GetFullPath(layoutPath);
        if (NativePngCoverImage(root) is { } name)
            return BootPng.Load(ResolveDesktopWallpaperImagePath(layoutPath, name));

        int background = root.Background is { } color ? Convert.ToInt32(color[1..], 16) : DesktopColor;
        return ComposeDesktopWallpaper(layoutPath, root, background);
    }

    private static BootPng? ComposeDesktopWallpaper(string layoutPath, VisualDesignNode root, int background)
    {
        if (root.BackgroundImage is null && root.WallpaperLayers.Count == 0)
            return null;

        int width = root.WallpaperCanvasWidth;
        int height = root.WallpaperCanvasHeight;
        var target = new BootPng(width, height, new byte[width * height * 4]);
        for (int i = 0; i < target.Pixels.Length; i += 4)
        {
            target.Pixels[i] = (byte)(background >> 16);
            target.Pixels[i + 1] = (byte)(background >> 8);
            target.Pixels[i + 2] = (byte)background;
            target.Pixels[i + 3] = 255;
        }

        if (root.BackgroundImage is { } name)
        {
            string path = ResolveDesktopWallpaperImagePath(layoutPath, name);
            if (IsSvgWallpaper(path))
                PaintWallpaperImage(WallpaperSvg.Load(path, width, height, cover: true), target, 0, 0, width, height);
            else
                PaintWallpaperCover(BootPng.Load(path), target);
        }

        foreach (VisualWallpaperLayer layer in root.WallpaperLayers.OrderBy(layer => layer.ZIndex))
        {
            string path = ResolveDesktopWallpaperImagePath(layoutPath, layer.Image);
            if (layer.X >= width || layer.Y >= height || layer.X + layer.Width <= 0 || layer.Y + layer.Height <= 0)
                continue;
            BootPng image = IsSvgWallpaper(path) ? WallpaperSvg.Load(path, layer.Width, layer.Height) : BootPng.Load(path);
            PaintWallpaperImage(image, target, layer.X, layer.Y, layer.Width, layer.Height);
        }
        return target;
    }

    private static void PaintWallpaperCover(BootPng source, BootPng target)
    {
        double scale = Math.Max((double)target.Width / source.Width, (double)target.Height / source.Height);
        int width = (int)Math.Ceiling(source.Width * scale);
        int height = (int)Math.Ceiling(source.Height * scale);
        PaintWallpaperImage(source, target, (target.Width - width) / 2, (target.Height - height) / 2, width, height);
    }

    private static void PaintWallpaperImage(BootPng source, BootPng target, int x, int y, int width, int height)
    {
        int left = Math.Max(0, x);
        int right = Math.Min(target.Width, x + width);
        int top = Math.Max(0, y);
        int bottom = Math.Min(target.Height, y + height);
        bool unscaled = width == source.Width && height == source.Height;
        double stepX = (double)source.Width / width;
        double stepY = (double)source.Height / height;
        Span<byte> pixel = stackalloc byte[4];
        for (int targetY = top; targetY < bottom; targetY++)
        {
            double sourceY = Math.Clamp((targetY - y + 0.5) * stepY - 0.5, 0, source.Height - 1);
            int sourceTop = (int)sourceY;
            int sourceBottom = Math.Min(sourceTop + 1, source.Height - 1);
            for (int targetX = left; targetX < right; targetX++)
            {
                if (unscaled)
                    source.Pixels.AsSpan(((targetY - y) * source.Width + targetX - x) * 4, 4).CopyTo(pixel);
                else
                {
                    double sourceX = Math.Clamp((targetX - x + 0.5) * stepX - 0.5, 0, source.Width - 1);
                    int sourceLeft = (int)sourceX;
                    pixel.Clear();
                    SampleWidgetImage(source, sourceLeft, sourceTop, Math.Min(sourceLeft + 1, source.Width - 1), sourceBottom,
                        sourceX - sourceLeft, sourceY - sourceTop, pixel);
                    (pixel[0], pixel[2]) = (pixel[2], pixel[0]);
                }
                int alpha = pixel[3];
                if (alpha == 0)
                    continue;
                int output = (targetY * target.Width + targetX) * 4;
                for (int channel = 0; channel < 3; channel++)
                    target.Pixels[output + channel] = (byte)((pixel[channel] * alpha + target.Pixels[output + channel] * (255 - alpha) + 127) / 255);
            }
        }
    }

    private sealed partial class AssemblyOutput
    {
        private const string WallpaperPixels = "boot_desktop_wallpaper_pixels";

        private void DrawDesktopWallpaper(DesktopWallpaper image)
        {
            Push(image.Stretch ? 1 : 0);
            Format($"    pushl ${Address(WallpaperPixels)}");
            Push(image.Height, image.Width);
            Line("    call boot_gui_draw_wallpaper");
            Line("    addl $16, %esp");
        }

        private void EmitDesktopWallpaperData(DesktopWallpaper? image)
        {
            if (image is null)
                return;

            Line(".balign 2");
            Format($"{WallpaperPixels}:");
            Format($"    .incbin \"{DesktopWallpaper.PayloadFile}\"");
        }
    }
}
