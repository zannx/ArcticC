using ArcticC.Compiler;

namespace ArcticC.Tests;

public sealed class WallpaperSvgTests : IDisposable
{
    private const string InlinePng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGklEQVR4nGMUF+T+X+8h1MDAsPb/fzvrkwwAM9YGeqPJZcEAAAAASUVORK5CYII=";
    private readonly string directory = Directory.CreateTempSubdirectory("arcticc-wallpaper-svg-").FullName;

    [Fact]
    public void RendersAnExactStretchCanvasAndKeepsTransparency()
    {
        BootPng image = Render("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="-4 -2 8 4">
              <rect x="-4" y="-2" width="4" height="4" fill="#c54" />
            </svg>
            """, 16, 8);

        Assert.Equal(16, image.Width);
        Assert.Equal(8, image.Height);
        Assert.Equal(new byte[] { 204, 85, 68, 255 }, Pixel(image, 0, 7));
        Assert.Equal(new byte[] { 204, 85, 68, 255 }, Pixel(image, 7, 0));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(image, 8, 0));
    }

    [Fact]
    public void CoverPreservesProportionsAndCropsTheCenter()
    {
        const string svg = """
            <svg viewBox="0 0 8 4">
              <rect width="8" height="4" fill="#0c4" />
              <rect x="3" width="2" height="4" fill="#24f" />
            </svg>
            """;
        BootPng cover = Render(svg, 4, 4, cover: true);
        BootPng stretch = Render(svg, 4, 4);

        Assert.Equal(new byte[] { 34, 68, 255, 255 }, Pixel(cover, 1, 0));
        Assert.Equal(new byte[] { 34, 68, 255, 255 }, Pixel(cover, 2, 0));
        Assert.Equal(new byte[] { 0, 204, 68, 255 }, Pixel(cover, 0, 0));
        Assert.Equal(new byte[] { 17, 136, 162, 255 }, Pixel(stretch, 1, 0));
    }

    [Fact]
    public void CompositesOverlappingChildrenOfATranslucentGroupOnce()
    {
        BootPng image = Render("""
            <svg viewBox="0 0 12 10">
              <g transform="translate(2 2) scale(2)" fill="#f00" opacity="0.5">
                <rect width="3" height="2" />
                <rect x="2" width="3" height="2" />
              </g>
            </svg>
            """, 12, 10);

        Assert.Equal(new byte[] { 255, 0, 0, 128 }, Pixel(image, 3, 3));
        Assert.Equal(Pixel(image, 3, 3), Pixel(image, 7, 3));
        Assert.Equal(0, Pixel(image, 1, 3)[3]);
        Assert.Equal(0, Pixel(image, 3, 1)[3]);
    }

    [Fact]
    public void RendersLocalGradientsPathsWithHolesAndStrokes()
    {
        BootPng image = Render("""
            <svg viewBox="0 0 20 20">
              <defs>
                <linearGradient id="tint" x1="0%" x2="100%">
                  <stop offset="0" stop-color="#f00" />
                  <stop offset="1" stop-color="#00f" stop-opacity="0.5" />
                </linearGradient>
              </defs>
              <path d="M1 1 H19 V19 H1 Z M6 6 L14 6 14 14 6 14 Z" fill="url(#tint)" fill-rule="evenodd" />
              <path d="M2 17 C3 12 4 12 5 17 Q6 19 7 17" fill="none" stroke="#fff" stroke-width="1" />
            </svg>
            """, 20, 20);

        Assert.True(Pixel(image, 3, 3)[0] > Pixel(image, 3, 3)[2]);
        Assert.True(Pixel(image, 17, 3)[0] < Pixel(image, 17, 3)[2]);
        Assert.True(Pixel(image, 3, 3)[3] > Pixel(image, 17, 3)[3]);
        Assert.Equal(0, Pixel(image, 9, 9)[3]);
        Assert.True(Pixel(image, 3, 13)[1] > 0);
    }

    [Fact]
    public void FullCanvasEmbeddedPngPreservesEveryRgbaByte()
    {
        BootPng image = Render($$"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2 2">
              <image x="0" y="0" width="2" height="2" preserveAspectRatio="none" href="{{InlinePng}}"/>
            </svg>
            """, 2, 2);

        Assert.Equal(new byte[] { 23, 17, 11, 255, 150, 89, 29, 127, 0, 173, 255, 255, 62, 59, 201, 0 }, image.Pixels);
    }

    [Fact]
    public void EmbeddedPngCompositesAtTheAuthoredPosition()
    {
        BootPng image = Render($$"""
            <svg viewBox="0 0 4 3">
              <rect width="4" height="3" fill="#141e28"/>
              <image x="1" y="1" width="2" height="2" preserveAspectRatio="none" href="{{InlinePng}}"/>
            </svg>
            """, 4, 3);

        Assert.Equal(new byte[] { 23, 17, 11, 255 }, Pixel(image, 1, 1));
        Assert.Equal(new byte[] { 85, 59, 35, 255 }, Pixel(image, 2, 1));
        Assert.Equal(new byte[] { 0, 173, 255, 255 }, Pixel(image, 1, 2));
        Assert.Equal(new byte[] { 20, 30, 40, 255 }, Pixel(image, 2, 2));
        Assert.Equal(Pixel(image, 2, 2), Pixel(image, 0, 1));
    }

    [Fact]
    public void EmbeddedImageStretchDoesNotMixHiddenTransparentColors()
    {
        BootPng image = Render($$"""
            <svg viewBox="0 0 4 4">
              <image x="0" y="0" width="4" height="4" preserveAspectRatio="none" href="{{InlinePng}}"/>
            </svg>
            """, 4, 4);

        Assert.Equal(new byte[] { 0, 173, 255, 191 }, Pixel(image, 1, 3));
        Assert.Equal(0, Pixel(image, 3, 3)[3]);
    }

    [Fact]
    public void RejectsAnEmbeddedPngWithInvalidCompressedBytes()
    {
        const string corruptPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAB0lEQVRubyB6bGli+HDcMQAAAABJRU5ErkJggg==";
        const string template = "<svg><image width='2' height='2' href='PAYLOAD' /></svg>";

        NativeCompilationException error = Assert.Throws<NativeCompilationException>(() => Render(template.Replace("PAYLOAD", corruptPng), 2, 2));

        Assert.Contains("wallpaper.svg", error.Message);
    }

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY file SYSTEM 'file:///unavailable.svg'>]><svg>&file;</svg>", "DTD")]
    [InlineData("<svg><script>alert('hi')</script></svg>", "Unsupported SVG element 'script'")]
    [InlineData("<svg><image href='file:///unavailable.png' /></svg>", "inline base64 PNG")]
    [InlineData("<svg><g><image href='https://example.invalid/photo.png' /></g></svg>", "inline base64 PNG")]
    [InlineData("<svg><image href='data:image/svg+xml;base64,AAAA' /></svg>", "inline base64 PNG")]
    [InlineData("<svg><image href='data:image/png;base64,????' /></svg>", "Invalid base64 data")]
    [InlineData("<svg><rect width='12' height='12' fill='url(https://example.invalid/paint.svg)' /></svg>", "local gradient")]
    [InlineData("<svg><path d='M1 1 A2 2 0 0 0 3 3' /></svg>", "Unsupported SVG path command 'A'")]
    [InlineData("<svg viewBox='0 0 0 4' />", "viewBox dimensions must be positive")]
    public void RejectsExternalContentAndUnsupportedDrawingCommands(string svg, string expected)
    {
        NativeCompilationException error = Assert.Throws<NativeCompilationException>(() => Render(svg, 16, 16));
        Assert.Contains(expected, error.Message);
    }

    private BootPng Render(string markup, int width, int height, bool cover = false)
    {
        string path = Path.Combine(directory, "wallpaper.svg");
        File.WriteAllText(path, markup);
        return WallpaperSvg.Load(path, width, height, cover);
    }

    private static byte[] Pixel(BootPng image, int x, int y) =>
        image.Pixels.AsSpan((y * image.Width + x) * 4, 4).ToArray();

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
