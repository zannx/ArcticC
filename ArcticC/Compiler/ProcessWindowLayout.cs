using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed record ProcessWindowLayout(string ClickHandler, byte[] Descriptor)
{
    private const int BaseBytes = 204;
    private const int ExtendedBytes = 216;
    private const int ExtendedMagic = 0x31574941;
    private const int IconLimit = 24;
    private const int PaletteLimit = 16;
    private const int DefaultLetterSpacing = -2;

    internal static string SidecarPath(string source) => ProjectWorkspace.FindProcessLayoutPath(source) ??
        Path.ChangeExtension(source, ProjectWorkspace.LayoutExtension);

    internal static ProcessWindowLayout? LoadForSource(string source)
    {
        string path = SidecarPath(source);
        if (!File.Exists(path))
            return null;

        VisualDesignNode root;
        try { root = VisualMarkup.Load(path).Root; }
        catch (VisualMarkupException exception) { throw new NativeCompilationException(exception.Message); }
        if (!root.ProcessWindow)
            return null;
        if (ContainsConstraintLayout(root))
            throw Error(path, "ConstraintLayout is not supported in a packaged ProcessWindow.");
        if (root.Children is not [
            { Kind: VisualWidgetKind.StackPanel, Orientation: VisualOrientation.Vertical,
                Children: [{ Kind: VisualWidgetKind.TextBlock } label, { Kind: VisualWidgetKind.Button } button] } panel
            ] || button.Handler is not { Length: > 0 } click)
        {
            throw Error(path, "A process window requires a vertical StackPanel with one TextBlock followed by one Button with Click and nonempty text.");
        }

        int width = Size(path, "Window width", root.Width ?? 360, 256, 420);
        int buttonHeight = Size(path, "Button height", button.Height ?? 44, 28, 64);
        FreestandingVisualLayout.WidgetImage? icon = button.ButtonImage is { } name ? ReadIcon(path, name) : null;
        int paletteSize = 0;
        byte[] image = icon is null ? [] : EncodeIcon(icon.BgraPixels, out paletteSize);
        var data = new byte[ExtendedBytes + image.Length];
        Store(0, width);
        Store(4, Size(path, "Window height", root.Height ?? 196, 156, 280));
        Store(8, Color(root.Background, 0x122437));
        Store(12, Color(label.Foreground ?? root.Foreground, 0xE5F0F6));
        Store(16, Color(button.Background, 0x146459));
        Store(20, Color(button.Foreground ?? root.Foreground, 0xE5F0F6));
        Store(24, Size(path, "Button width", button.Width ?? 168, 80, width - 32));
        Store(28, buttonHeight);
        Text(32, 48, root.Text, "Window title", allowEmpty: false);
        Text(84, 64, label.Text, "TextBlock text", allowEmpty: true);
        Text(152, 48, button.Text, "Button text", allowEmpty: false);
        Store(BaseBytes, ExtendedMagic);
        int titleSpacing = root.LetterSpacing ?? DefaultLetterSpacing;
        int panelSpacing = panel.LetterSpacing ?? titleSpacing;
        data[208] = (byte)(sbyte)titleSpacing;
        data[209] = (byte)(sbyte)(label.LetterSpacing ?? panelSpacing);
        data[210] = (byte)(sbyte)(button.LetterSpacing ?? panelSpacing);
        if (icon is not null)
        {
            data[211] = (byte)icon.Width;
            data[212] = (byte)icon.Height;
            data[213] = (byte)paletteSize;
            image.CopyTo(data.AsSpan(ExtendedBytes));
        }
        return new ProcessWindowLayout(click, data);

        void Store(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);

        void Text(int offset, int capacity, string value, string name, bool allowEmpty)
        {
            int length = Encoding.UTF8.GetByteCount(value);
            if ((!allowEmpty && length == 0) || length > capacity || value.Any(char.IsControl))
                throw Error(path, $"{name} must fit in {capacity} UTF-8 bytes and use printable characters.");
            Store(offset, length);
            Encoding.UTF8.GetBytes(value, data.AsSpan(offset + sizeof(int), capacity));
        }
    }

    private static bool ContainsConstraintLayout(VisualDesignNode node) =>
        node.Kind == VisualWidgetKind.ConstraintLayout || node.Children.Any(ContainsConstraintLayout);

    private static FreestandingVisualLayout.WidgetImage ReadIcon(string layoutPath, string image)
    {
        string path = ResolveIconPath(layoutPath, image);
        BootPng decoded = BootPng.Load(path);
        return FreestandingVisualLayout.FitWidgetImage(decoded, IconLimit, IconLimit);
    }

    private static string ResolveIconPath(string layoutPath, string image) =>
        VisualMarkup.TryResolveButtonImagePath(Path.GetDirectoryName(layoutPath)!, image, out string? fullPath)
            ? fullPath : throw Error(layoutPath, $"Cannot read Button image '{image}' as a regular PNG file inside the layout folder.");

    // Code and UI data share one page. Four-bit color indices let a typical icon
    // keep alpha and color while taking only a few hundred bytes in the package.
    private static byte[] EncodeIcon(byte[] pixels, out int paletteSize)
    {
        const uint Transparent = 0;
        const byte MinimumAlpha = 8;
        var frequencies = new Dictionary<uint, int>();
        var source = new uint[pixels.Length / sizeof(uint)];
        for (int i = 0; i < source.Length; i++)
        {
            uint pixel = BinaryPrimitives.ReadUInt32LittleEndian(pixels.AsSpan(i * sizeof(uint)));
            if ((pixel >> 24) <= MinimumAlpha)
                continue;
            source[i] = pixel;
            frequencies[pixel] = frequencies.GetValueOrDefault(pixel) + 1;
        }

        var palette = new List<uint> { Transparent };
        var nearest = frequencies.ToDictionary(pair => pair.Key, pair => ColorDistance(pair.Key, Transparent));
        while (palette.Count < PaletteLimit && nearest.Count != 0)
        {
            uint color = nearest.Keys.MaxBy(pixel => (long)nearest[pixel] * frequencies[pixel]);
            palette.Add(color);
            nearest.Remove(color);
            foreach (uint remaining in frequencies.Keys)
            {
                if (nearest.TryGetValue(remaining, out int distance))
                    nearest[remaining] = Math.Min(distance, ColorDistance(remaining, color));
            }
        }

        paletteSize = palette.Count;
        int indexStart = paletteSize * sizeof(uint);
        var data = new byte[indexStart + (source.Length + 1) / 2];
        for (int i = 0; i < paletteSize; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i * sizeof(uint)), palette[i]);
        var indices = frequencies.Keys.ToDictionary(pixel => pixel,
            pixel => Enumerable.Range(0, palette.Count).MinBy(index => ColorDistance(pixel, palette[index])));
        for (int i = 0; i < source.Length; i++)
            data[indexStart + i / 2] |= (byte)(indices.GetValueOrDefault(source[i]) << (4 * (i % 2)));
        return data;
    }

    private static int ColorDistance(uint first, uint second)
    {
        int firstAlpha = (int)(first >> 24);
        int secondAlpha = (int)(second >> 24);
        int alpha = firstAlpha - secondAlpha;
        int distance = 2 * alpha * alpha;
        for (int shift = 0; shift < 24; shift += 8)
        {
            int difference = ((int)((first >> shift) & 255) * firstAlpha -
                              (int)((second >> shift) & 255) * secondAlpha) / 255;
            distance += difference * difference;
        }
        return distance;
    }

    internal static void Emit(TextWriter output, ProcessWindowLayout? layout)
    {
        output.WriteLine(".balign 4");
        output.WriteLine("boot_user_window_layout:");
        if (layout is not null)
        {
            foreach (byte[] chunk in layout.Descriptor.Chunk(16))
                output.WriteLine("    .byte " + string.Join(", ", chunk));
        }
        output.WriteLine("boot_user_window_layout_end:");
    }

    private static int Color(string? hex, int defaultColor) => hex is null ? defaultColor
        : int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static int Size(string path, string name, int value, int minimum, int maximum) => value >= minimum && value <= maximum
        ? value : throw Error(path, $"{name} must be between {minimum} and {maximum} pixels.");

    private static NativeCompilationException Error(string path, string message) => new($"{path}: {message}");
}
