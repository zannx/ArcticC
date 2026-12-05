using System.Globalization;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Tests;

public sealed class FreestandingWidgetGraphicsTests
{
    [Fact]
    public void WallpaperLayersBlendAfterSortingByDepthAndKeepDeclarationOrderOnTies()
    {
        using var scratch = new LayoutDirectory();
        scratch.Xml("red.svg", """<svg viewBox="0 0 1 1"><rect width="1" height="1" fill="#ff0000" /></svg>""");
        scratch.Xml("green.svg", """<svg viewBox="0 0 1 1"><rect width="1" height="1" fill="#00ff00" fill-opacity="0.5" /></svg>""");
        scratch.Xml("blue.svg", """<svg viewBox="0 0 1 1"><rect width="1" height="1" fill="#0000ff" /></svg>""");
        string layout = scratch.Layout("""
            <Window Role="Desktop" Title="Namizje" Background="#102030">
                <WallpaperLayer Image="green.svg" ZIndex="20" X="-2" Y="0" Width="12" Height="10" />
                <WallpaperLayer Image="blue.svg" ZIndex="20" X="3" Y="0" Width="3" Height="10" />
                <WallpaperLayer Image="red.svg" ZIndex="-10" X="0" Y="0" Width="20" Height="10" />
            </Window>
            """);

        var image = Assert.IsType<BootPng>(FreestandingVisualLayout.LoadDesktopWallpaperPreview(layout, VisualMarkup.Load(layout).Root));
        Assert.Equal((1024, 768), (image.Width, image.Height));
        Assert.InRange(Pixel(0, 5)[0], (byte)126, (byte)129);
        Assert.InRange(Pixel(0, 5)[1], (byte)126, (byte)129);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(4, 5));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(15, 5));
        Assert.Equal(new byte[] { 16, 32, 48, 255 }, Pixel(25, 5));

        byte[] Pixel(int x, int y) => image.Pixels.AsSpan((y * image.Width + x) * 4, 4).ToArray();
    }

    [Fact]
    public void ButtonImageRetainsItsAspectRatioAndFiltersColorWithAlpha()
    {
        using var scratch = new LayoutDirectory();
        // Alternating opaque red and transparent green source pixels.
        scratch.Png("icon.png", "iVBORw0KGgoAAAANSUhEUgAAABgAAAABCAYAAADErm6rAAAAEklEQVR4nGP4z8DwnwFM0IYGAOnLI92n9Yt4AAAAAElFTkSuQmCC");
        string layout = scratch.Layout("""
            <Window Title="" Width="100">
                <Button Text="Icon" Width="24" Height="40" Image="icon.png" />
            </Window>
            """);

        string assembly = Emit(layout);
        Assert.Contains("call boot_gui_draw_alpha_pixels", assembly);
        byte[] image = ReadData(assembly, "boot_view_text_image_0");
        Assert.Equal(12 * 1 * 4, image.Length);
        foreach (byte[] pixel in image.Chunk(4))
            Assert.Equal(new byte[] { 0, 0, 255, 128 }, pixel);
    }

    [Fact]
    public void RoundedFillUsesClampedBandsAndDoesNotLetTheImageEscapeItsCorners()
    {
        using var scratch = new LayoutDirectory();
        // An opaque red image fills its available 68-pixel by 32-pixel area.
        scratch.Png("icon.png", "iVBORw0KGgoAAAANSUhEUgAAAEQAAAAgCAYAAACrdt7+AAAASUlEQVR4nO3QIRIAIADDsP3/00OiUUxE1PeSJtUtvwfWAgIECBAgQIAAATISECBAgAABAgQIkJGAAAECBAgQIECAjAQECJC+gBwBEe/xsGi+rAAAAABJRU5ErkJggg==");
        string layout = scratch.Layout("""
            <Window Title="" Width="140">
                <Button Text="Icon" Width="80" Height="40" CornerRadius="128" Image="icon.png" />
            </Window>
            """);

        string assembly = Emit(layout);
        Assert.Contains("call boot_view_text_rounded_fill", assembly);
        byte[] bands = ReadData(assembly, "boot_view_text_rounded_radius_20");
        Assert.Equal(20, bands.Where((_, index) => index % 2 == 1).Sum(value => (int)value));
        Assert.True(bands[0] > 0);
        Assert.Equal(new byte[] { 0, 0 }, bands[^2..]);

        byte[] image = ReadData(assembly, "boot_view_text_image_0");
        Assert.Equal(68 * 32 * 4, image.Length);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, image[..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image[4..8]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, image[(67 * 4)..(68 * 4)]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image[(68 * 4)..(69 * 4)]);
    }

    [Fact]
    public void MissingButtonImageNamesItsLayoutAndRelativeAsset()
    {
        using var scratch = new LayoutDirectory();
        string layout = scratch.Layout("""
            <Window Title="Missing image">
                <Button Text="Icon" Image="icons/missing.png" />
            </Window>
            """);

        NativeCompilationException error = Assert.Throws<NativeCompilationException>(() => Emit(layout));
        Assert.Contains(layout, error.Message);
        Assert.Contains("icons/missing.png", error.Message);
    }

    private static string Emit(string layout) => FreestandingVisualLayout.Load(layout)
        .Emit(static (_, _) => ("test_button", 1), static _ => "test_action");

    private static byte[] ReadData(string assembly, string label)
    {
        string[] lines = assembly.Split('\n', StringSplitOptions.TrimEntries);
        int start = Array.IndexOf(lines, label + ":");
        Assert.True(start >= 0, $"The emitted data does not contain {label}.");
        return lines.Skip(start + 1).TakeWhile(line => line.StartsWith(".byte ", StringComparison.Ordinal))
            .SelectMany(line => line[6..].Split(','))
            .Select(number => byte.Parse(number, CultureInfo.InvariantCulture)).ToArray();
    }

    private sealed class LayoutDirectory : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("arcticc-widget-graphics-");

        internal string Layout(string xml)
        {
            string path = Path.Combine(root.FullName, "layout.arcticui");
            File.WriteAllText(path, xml);
            return path;
        }

        internal void Png(string file, string base64) =>
            File.WriteAllBytes(Path.Combine(root.FullName, file), Convert.FromBase64String(base64));

        internal void Xml(string file, string xml) => File.WriteAllText(Path.Combine(root.FullName, file), xml);

        public void Dispose() => root.Delete(recursive: true);
    }
}
