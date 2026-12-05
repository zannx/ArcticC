using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private const int MaximumWidgetImageDimension = 192;
    private const int MaximumWidgetImageBytes = 2 * 1024 * 1024;

    internal sealed record WidgetImage(int Width, int Height, byte[] BgraPixels);
    private sealed record CornerBand(int Inset, int Rows);

    internal static IReadOnlyList<string> GetWidgetImagePaths(string layoutPath)
    {
        string fullPath = Path.GetFullPath(layoutPath);
        try
        {
            return EnumerateImageNames(VisualMarkup.Load(fullPath).Root)
                .Select(name => ResolveWidgetImagePath(fullPath, name))
                .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        }
        catch (VisualMarkupException exception)
        {
            throw new NativeCompilationException(exception.Message);
        }
    }

    private static IEnumerable<string> EnumerateImageNames(VisualDesignNode node)
    {
        if (node.ButtonImage is { } name)
            yield return name;
        foreach (VisualDesignNode child in node.Children)
            foreach (string childName in EnumerateImageNames(child))
                yield return childName;
    }

    private static string ResolveWidgetImagePath(string layoutPath, string name)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(layoutPath))!;
        return VisualMarkup.TryResolveButtonImagePath(directory, name, out string? path) ? path :
            throw new NativeCompilationException($"{layoutPath}: Cannot read button image '{name}' as a regular PNG file inside the layout folder.");
    }

    private sealed partial class LayoutMeasure
    {
        private readonly Dictionary<(string Path, int Width, int Height), WidgetImage> measuredWidgetImages = [];

        private WidgetImage? MeasureButtonImage(VisualDesignNode node, int availableWidth, int availableHeight)
        {
            if (node.ButtonImage is not { } name)
                return null;
            if (availableWidth < 1 || availableHeight < 1)
                throw Error("The Button has no room for its image.");

            int width = Math.Min(availableWidth, MaximumWidgetImageDimension);
            int height = Math.Min(availableHeight, MaximumWidgetImageDimension);
            string imagePath = ResolveWidgetImagePath(path, name);
            var key = (imagePath, width, height);
            if (!measuredWidgetImages.TryGetValue(key, out WidgetImage? image))
            {
                image = FitWidgetImage(BootPng.Load(imagePath), width, height);
                measuredWidgetImages.Add(key, image);
            }
            return image;
        }
    }

    internal static WidgetImage FitWidgetImage(BootPng source, int availableWidth, int availableHeight, bool enlarge = false)
    {
        double scale = Math.Min((double)availableWidth / source.Width, (double)availableHeight / source.Height);
        if (!enlarge)
            scale = Math.Min(1, scale);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale, MidpointRounding.AwayFromZero));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale, MidpointRounding.AwayFromZero));
        return ScaleWidgetImage(source, width, height);
    }

    private static WidgetImage ScaleWidgetImage(BootPng source, int width, int height)
    {
        var target = new byte[width * height * 4];
        double stepX = (double)source.Width / width;
        double stepY = (double)source.Height / height;
        for (int y = 0; y < height; y++)
        {
            double sourceY = Math.Clamp((y + 0.5) * stepY - 0.5, 0, source.Height - 1);
            int top = (int)sourceY;
            int bottom = Math.Min(top + 1, source.Height - 1);
            double fractionY = sourceY - top;
            for (int x = 0; x < width; x++)
            {
                double sourceX = Math.Clamp((x + 0.5) * stepX - 0.5, 0, source.Width - 1);
                int left = (int)sourceX;
                int right = Math.Min(left + 1, source.Width - 1);
                double fractionX = sourceX - left;
                SampleWidgetImage(source, left, top, right, bottom, fractionX, fractionY, target.AsSpan((y * width + x) * 4, 4));
            }
        }
        return new WidgetImage(width, height, target);
    }

    private static void SampleWidgetImage(BootPng source, int left, int top, int right, int bottom,
        double fractionX, double fractionY, Span<byte> pixel)
    {
        // Weight color by alpha while filtering to keep transparent source colors out of the edges.
        Span<int> offsets = stackalloc int[4]
        {
            (top * source.Width + left) * 4, (top * source.Width + right) * 4,
            (bottom * source.Width + left) * 4, (bottom * source.Width + right) * 4,
        };
        Span<double> coverage = stackalloc double[4]
        {
            (1 - fractionX) * (1 - fractionY), fractionX * (1 - fractionY),
            (1 - fractionX) * fractionY, fractionX * fractionY,
        };
        double alpha = 0;
        for (int sample = 0; sample < offsets.Length; sample++)
        {
            coverage[sample] *= source.Pixels[offsets[sample] + 3];
            alpha += coverage[sample];
        }
        if (alpha < 0.5)
            return;

        for (int channel = 0; channel < 3; channel++)
        {
            double value = 0;
            for (int sample = 0; sample < offsets.Length; sample++)
                value += coverage[sample] * source.Pixels[offsets[sample] + 2 - channel];
            pixel[channel] = (byte)Math.Round(value / alpha);
        }
        pixel[3] = (byte)Math.Round(alpha);
    }

    private static IReadOnlyList<CornerBand> RoundedCornerBands(int radius)
    {
        var bands = new List<CornerBand>();
        int previousInset = radius;
        for (int row = 0; row < radius; row++)
        {
            int inset = RoundedCornerInset(radius, row);
            if (inset == previousInset && bands.Count != 0)
                bands[^1] = bands[^1] with { Rows = bands[^1].Rows + 1 };
            else
                bands.Add(new CornerBand(inset, 1));
            previousInset = inset;
        }
        return bands;
    }

    private static int RoundedCornerInset(int radius, int row)
    {
        if (row >= radius)
            return 0;

        // Distances are doubled to measure the centers of raster pixels with integers.
        int doubledY = 2 * (radius - row) - 1;
        int remaining = 4 * radius * radius - doubledY * doubledY;
        int inset = 0;
        for (int doubledX = 2 * radius - 1; doubledX * doubledX > remaining; doubledX -= 2)
            inset++;
        return inset;
    }

    private static int FitCornerRadius(int width, int height, int? radius) =>
        Math.Clamp(radius.GetValueOrDefault(), 0, Math.Min(VisualMarkup.MaxCornerRadius, Math.Min(width, height) / 2));

    private sealed partial class AssemblyOutput
    {
        private readonly Dictionary<WidgetImage, string> widgetImages = [];
        private readonly Dictionary<(WidgetImage Image, int Width, int Height, int Radius), WidgetImage> maskedImages = [];
        private readonly Dictionary<int, IReadOnlyList<CornerBand>> roundedBands = [];
        private int widgetImageBytes;
        private string RoundedFillLabel => textLabelPrefix + "rounded_fill";

        private void DrawRoundedRectangle(int x, int y, int width, int height, int color, int? radius) =>
            DrawRoundedRectangle(x, y, width, height, FormattableString.Invariant($"${color}"), radius);

        private void DrawRoundedRectangle(int x, int y, int width, int height, string colorOperand, int? radius)
        {
            if (width <= 0 || height <= 0)
                return;
            int corner = FitCornerRadius(width, height, radius);
            if (corner == 0)
            {
                Format($"    pushl {colorOperand}");
                Push(height, width, y, x);
                Line("    call boot_gui_fill");
                Line("    addl $20, %esp");
                return;
            }

            if (!roundedBands.ContainsKey(corner))
                roundedBands.Add(corner, RoundedCornerBands(corner));
            Format($"    pushl ${Address(RoundedTableLabel(corner))}");
            Push(corner);
            Format($"    pushl {colorOperand}");
            Push(height, width, y, x);
            Format($"    call {RoundedFillLabel}");
            Line("    addl $28, %esp");
        }

        private void DrawWidgetImage(WidgetImage image, int x, int y, int width, int height, int? radius = null)
        {
            int corner = FitCornerRadius(width, height, radius);
            if (corner != 0)
            {
                var key = (image, width, height, corner);
                if (!maskedImages.TryGetValue(key, out WidgetImage? masked))
                {
                    masked = MaskWidgetImage(image, width, height, corner);
                    maskedImages.Add(key, masked);
                }
                image = masked;
            }

            string label = RegisterWidgetImage(image);
            Format($"    pushl ${Address(label)}");
            Push(image.Height, image.Width, y + (height - image.Height) / 2, x + (width - image.Width) / 2);
            Line("    call boot_gui_draw_alpha_pixels");
            Line("    addl $20, %esp");
        }

        private string RegisterWidgetImage(WidgetImage image)
        {
            if (!widgetImages.TryGetValue(image, out string? label))
            {
                widgetImageBytes += image.BgraPixels.Length;
                if (widgetImageBytes > MaximumWidgetImageBytes)
                    throw new NativeCompilationException("Embedded button images exceed 2 MiB. Reduce the number or size of the images.");
                label = FormattableString.Invariant($"{textLabelPrefix}image_{widgetImages.Count}");
                widgetImages.Add(image, label);
            }
            return label;
        }

        private static WidgetImage MaskWidgetImage(WidgetImage image, int width, int height, int radius)
        {
            int x = (width - image.Width) / 2;
            int y = (height - image.Height) / 2;
            byte[]? pixels = null;
            int stride = image.Width * 4;
            for (int row = 0; row < image.Height; row++)
            {
                int edge = Math.Min(y + row, height - 1 - y - row);
                int inset = RoundedCornerInset(radius, edge);
                int left = Math.Clamp(inset - x, 0, image.Width);
                int right = Math.Clamp(x + image.Width - (width - inset), 0, image.Width);
                if (left == 0 && right == 0)
                    continue;

                pixels ??= (byte[])image.BgraPixels.Clone();
                Span<byte> line = pixels.AsSpan(row * stride, stride);
                line[..(left * 4)].Clear();
                line[(stride - right * 4)..].Clear();
            }
            return pixels is null ? image : image with { BgraPixels = pixels };
        }

        internal string EmitWidgetGraphicsAssembly()
        {
            int start = output.Length;
            if (roundedBands.Count != 0)
            {
                EmitRoundedFillRoutine();
                foreach ((int radius, IReadOnlyList<CornerBand> bands) in roundedBands)
                {
                    Format($"{RoundedTableLabel(radius)}:");
                    foreach (CornerBand band in bands)
                        Format($"    .byte {band.Inset}, {band.Rows}");
                    Line("    .byte 0, 0");
                }
            }
            foreach ((WidgetImage image, string label) in widgetImages)
            {
                Line(".balign 4");
                Format($"{label}:");
                foreach (byte[] chunk in image.BgraPixels.Chunk(24))
                    Line("    .byte " + string.Join(", ", chunk.Select(value => value.ToString(CultureInfo.InvariantCulture))));
            }
            return output.ToString(start, output.Length - start);
        }

        private string RoundedTableLabel(int radius) => FormattableString.Invariant($"{textLabelPrefix}rounded_radius_{radius}");

        private void EmitRoundedFillRoutine()
        {
            string label = RoundedFillLabel;
            output.AppendLine($$"""
                # cdecl rounded_fill(x, y, width, height, rgb, radius, bands)
                {{label}}:
                    pushl %ebp
                    movl %esp, %ebp
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    subl $8, %esp

                    # The rectangular middle band is always full width.
                    movl 20(%ebp), %ecx
                    subl 28(%ebp), %ecx
                    subl 28(%ebp), %ecx
                    jle {{label}}_corners
                    pushl 24(%ebp)
                    pushl %ecx
                    pushl 16(%ebp)
                    movl 12(%ebp), %eax
                    addl 28(%ebp), %eax
                    pushl %eax
                    pushl 8(%ebp)
                    call boot_gui_fill
                    addl $20, %esp

                {{label}}_corners:
                    movl 32(%ebp), %esi
                    xorl %ebx, %ebx
                {{label}}_next:
                    movzbl 1(%esi), %edi
                    testl %edi, %edi
                    jz {{label}}_done
                    movzbl (%esi), %edx
                    movl 16(%ebp), %eax
                    subl %edx, %eax
                    subl %edx, %eax
                    movl %eax, -16(%ebp)
                    addl 8(%ebp), %edx
                    movl %edx, -20(%ebp)

                    movl 12(%ebp), %eax
                    addl %ebx, %eax
                    call {{label}}_band
                    movl 12(%ebp), %eax
                    addl 20(%ebp), %eax
                    subl %ebx, %eax
                    subl %edi, %eax
                    call {{label}}_band

                    addl %edi, %ebx
                    addl $2, %esi
                    jmp {{label}}_next
                {{label}}_done:
                    addl $8, %esp
                    popl %edi
                    popl %esi
                    popl %ebx
                    popl %ebp
                    ret

                {{label}}_band:
                    pushl 24(%ebp)
                    pushl %edi
                    pushl -16(%ebp)
                    pushl %eax
                    pushl -20(%ebp)
                    call boot_gui_fill
                    addl $20, %esp
                    ret
                """);
        }
    }
}
