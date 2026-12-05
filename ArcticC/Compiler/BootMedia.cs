using System.Globalization;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed record BootMotionFrame(int Tick, int X, int Y, int Sprite);

internal sealed record BootMedia(bool HasBackground, int X, int Y, int Width, int Height,
    int FrameCount, int FrameDelayTicks, byte[] Pixels, IReadOnlyList<BootMotionFrame> MotionFrames)
{
    internal const string PayloadFile = "boot-media.bin";
    private const int CanvasWidth = FreestandingVisualLayout.ScreenWidth;
    private const int CanvasHeight = FreestandingVisualLayout.ScreenHeight;
    private const int PixelBytes = 4;
    private const int MaximumFrames = 60;
    private const int MaximumBytes = 12 * 1024 * 1024;
    private const int MaximumAnimationTicks = 1000;
    private const int MotionStepTicks = 3;

    internal static BootMedia? Load(string layoutPath, VisualDesignNode root)
    {
        if (root.Image is null && root.Animation is null && root.AnimationImage is null)
            return null;

        (string? image, string[] frames) = FindSources(layoutPath, root);
        BootPng? first = frames.Length == 0 ? null : BootPng.Load(frames[0]);
        int width = first?.Width ?? 0;
        int height = first?.Height ?? 0;
        bool moving = root.MotionPath.Count != 0;
        int x = moving ? root.MotionPath[0].X : root.AnimationX ?? (CanvasWidth - width) / 2;
        int y = moving ? root.MotionPath[0].Y : root.AnimationY ?? (CanvasHeight - height) / 2;
        int ticks = root.AnimationImage is not null && !moving ? 65 : ToTicks(root.FrameDurationMs ?? 100);

        if (!FitsCanvas(x, y, width, height))
            throw new NativeCompilationException($"{layoutPath}: The animation image must fit the {CanvasWidth}×{CanvasHeight} boot canvas at the specified position.");
        if (!moving && frames.Length * ticks > MaximumAnimationTicks)
            throw new NativeCompilationException($"{layoutPath}: The boot animation can last up to 10 seconds. Reduce its frame count or FrameDurationMs.");
        IReadOnlyList<BootMotionFrame> motion = moving
            ? SampleMotion(layoutPath, root.MotionPath, width, height, frames.Length, ticks)
            : [];

        int frameBytes = width * height * PixelBytes;
        int backgroundBytes = image is null ? 0 : CanvasWidth * CanvasHeight * PixelBytes;
        long length = backgroundBytes + (long)frameBytes * frames.Length;
        if (length > MaximumBytes)
            throw new NativeCompilationException($"{layoutPath}: The compiled boot media exceeds 12 MiB. Use smaller animation frames or fewer images.");

        byte[] pixels = new byte[(int)length];
        int backgroundColor = root.Background is { } color
            ? int.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : 0;
        Span<byte> backdrop = pixels.AsSpan(0, backgroundBytes);
        if (image is not null)
            PaintBackground(BootPng.Load(image), backdrop, backgroundColor);

        for (int i = 0; i < frames.Length; i++)
        {
            BootPng frame = i == 0 ? first! : BootPng.Load(frames[i]);
            if (frame.Width != width || frame.Height != height)
                throw new NativeCompilationException($"{frames[i]}: All animation frames must have the dimensions of the first frame ({width}×{height}).");

            Span<byte> patch = pixels.AsSpan(backgroundBytes + i * frameBytes, frameBytes);
            if (moving)
                WriteAlphaFrame(frame.Pixels, patch);
            else
                CompositeFrame(frame, patch, backdrop, x, y, backgroundColor);
        }

        return new BootMedia(image is not null, x, y, width, height, frames.Length, ticks, pixels, motion);
    }

    internal static (string? Image, string[] Frames) FindSources(string layoutPath, VisualDesignNode root)
    {
        string? image = root.Image is { } file ? ResolvePng(layoutPath, file, "Image") : null;
        if (root.AnimationImage is { } sprite)
            return (image, [ResolvePng(layoutPath, sprite, "AnimationImage")]);
        if (root.Animation is not { } folder)
            return (image, []);

        string directory = ResolveAsset(layoutPath, folder, "Animation");
        string[] frames = Directory.EnumerateFiles(directory)
            .Where(file => string.Equals(Path.GetExtension(file), ".png", StringComparison.OrdinalIgnoreCase))
            .Take(MaximumFrames + 1)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (frames.Length is 0 or > MaximumFrames)
            throw new NativeCompilationException($"{directory}: An animation folder requires 1 to {MaximumFrames} PNG files.");
        return (image, frames);
    }

    private static string ResolvePng(string layoutPath, string name, string attribute)
    {
        string path = ResolveAsset(layoutPath, name, attribute);
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new NativeCompilationException($"{layoutPath}: {attribute} must point to a PNG file.");
        return path;
    }

    private static IReadOnlyList<BootMotionFrame> SampleMotion(string path, IReadOnlyList<VisualMotionPoint> points,
        int width, int height, int spriteCount, int spriteTicks)
    {
        var frames = new List<BootMotionFrame> { new(0, points[0].X, points[0].Y, 0) };
        int elapsedMs = 0;
        int elapsed = 0;
        for (int i = 1; i < points.Count; i++)
        {
            VisualMotionPoint start = points[i - 1];
            VisualMotionPoint end = points[i];
            if (!FitsCanvas(end.X, end.Y, width, height))
                throw new NativeCompilationException($"{path}: The animation image falls outside the {CanvasWidth}×{CanvasHeight} canvas at motion point {i + 1}.");

            elapsedMs += end.DurationMs;
            int endTick = ToTicks(elapsedMs);
            if (endTick > MaximumAnimationTicks)
                throw new NativeCompilationException($"{path}: The motion path can last up to 10 seconds.");

            int duration = endTick - elapsed;
            for (int segmentTick = 0; segmentTick < duration;)
            {
                int nextSprite = spriteCount > 1 ? spriteTicks - (elapsed + segmentTick) % spriteTicks : MotionStepTicks;
                segmentTick += Math.Min(duration - segmentTick, Math.Min(MotionStepTicks, nextSprite));
                double progress = Ease((double)segmentTick / duration, end.Easing);
                int x = (int)Math.Round(Interpolate(start.X, end.X, progress), MidpointRounding.AwayFromZero);
                int y = (int)Math.Round(Interpolate(start.Y, end.Y, progress), MidpointRounding.AwayFromZero);
                int tick = elapsed + segmentTick;
                int sprite = tick / spriteTicks % spriteCount;
                BootMotionFrame previous = frames[^1];
                if (segmentTick == duration || x != previous.X || y != previous.Y || sprite != previous.Sprite)
                    frames.Add(new BootMotionFrame(tick, x, y, sprite));
            }
            elapsed = endTick;
        }
        return frames;
    }

    private static double Ease(double progress, VisualMotionEasing easing) => easing switch
    {
        VisualMotionEasing.EaseIn => progress * progress,
        VisualMotionEasing.EaseOut => 1 - (1 - progress) * (1 - progress),
        VisualMotionEasing.EaseInOut => progress < 0.5
            ? 2 * progress * progress
            : 1 - 2 * (1 - progress) * (1 - progress),
        _ => progress,
    };

    private static int ToTicks(int milliseconds) => (milliseconds + 9) / 10;

    private static bool FitsCanvas(int x, int y, int width, int height) =>
        x >= 0 && y >= 0 && x <= CanvasWidth - width && y <= CanvasHeight - height;

    private static void WriteAlphaFrame(ReadOnlySpan<byte> rgba, Span<byte> bgra)
    {
        for (int i = 0; i < rgba.Length; i += PixelBytes)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
    }

    private static string ResolveAsset(string layoutPath, string name, string attribute)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(layoutPath))!;
        if (!Path.IsPathRooted(name))
        {
            string path = Path.GetFullPath(name, root);
            string relative = Path.GetRelativePath(root, path);
            if (!Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                return path;
        }

        throw new NativeCompilationException($"{layoutPath}: {attribute} must be a relative path inside the boot layout folder.");
    }

    private static void PaintBackground(BootPng image, Span<byte> destination, int color)
    {
        for (int i = 0; i < destination.Length; i += PixelBytes)
        {
            destination[i] = (byte)color;
            destination[i + 1] = (byte)(color >> 8);
            destination[i + 2] = (byte)(color >> 16);
        }

        double scale = Math.Min((double)CanvasWidth / image.Width, (double)CanvasHeight / image.Height);
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        int left = (CanvasWidth - width) / 2;
        int top = (CanvasHeight - height) / 2;
        Sample[] horizontal = CreateSamples(image.Width, width);
        Sample[] vertical = CreateSamples(image.Height, height);
        for (int y = 0; y < height; y++)
        {
            Sample row = vertical[y];
            for (int x = 0; x < width; x++)
            {
                Sample column = horizontal[x];
                int upperLeft = (row.Near * image.Width + column.Near) * PixelBytes;
                int upperRight = (row.Near * image.Width + column.Far) * PixelBytes;
                int lowerLeft = (row.Far * image.Width + column.Near) * PixelBytes;
                int lowerRight = (row.Far * image.Width + column.Far) * PixelBytes;
                int output = ((top + y) * CanvasWidth + left + x) * PixelBytes;
                for (int channel = 0; channel < 3; channel++)
                {
                    int sourceChannel = 2 - channel;
                    byte baseValue = destination[output + channel];
                    double upper = Interpolate(Flatten(image.Pixels, upperLeft, sourceChannel, baseValue),
                        Flatten(image.Pixels, upperRight, sourceChannel, baseValue), column.Weight);
                    double lower = Interpolate(Flatten(image.Pixels, lowerLeft, sourceChannel, baseValue),
                        Flatten(image.Pixels, lowerRight, sourceChannel, baseValue), column.Weight);
                    destination[output + channel] = (byte)Math.Round(Interpolate(upper, lower, row.Weight));
                }
            }
        }
    }

    private static Sample[] CreateSamples(int sourceSize, int targetSize)
    {
        var samples = new Sample[targetSize];
        for (int i = 0; i < targetSize; i++)
        {
            double position = Math.Clamp((i + 0.5) * sourceSize / targetSize - 0.5, 0, sourceSize - 1);
            int near = (int)position;
            samples[i] = new Sample(near, Math.Min(sourceSize - 1, near + 1), position - near);
        }
        return samples;
    }

    private static double Interpolate(double first, double second, double weight) =>
        first + (second - first) * weight;

    private static void CompositeFrame(BootPng frame, Span<byte> patch, ReadOnlySpan<byte> background,
        int left, int top, int color)
    {
        for (int y = 0; y < frame.Height; y++)
        {
            int row = ((top + y) * CanvasWidth + left) * PixelBytes;
            for (int x = 0; x < frame.Width; x++)
            {
                int source = (y * frame.Width + x) * PixelBytes;
                int target = row + x * PixelBytes;
                for (int channel = 0; channel < 3; channel++)
                {
                    byte baseValue = background.IsEmpty ? (byte)(color >> (8 * channel)) : background[target + channel];
                    patch[source + channel] = Flatten(frame.Pixels, source, 2 - channel, baseValue);
                }
            }
        }
    }

    private static byte Flatten(byte[] pixels, int start, int channel, byte background)
    {
        int alpha = pixels[start + 3];
        return (byte)((pixels[start + channel] * alpha + background * (255 - alpha) + 127) / 255);
    }

    private readonly record struct Sample(int Near, int Far, double Weight);
}
