using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using ArcticC.Compiler;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal static class DesktopWallpaper
{
    private const int MaximumSourceBytes = 32 * 1024 * 1024;
    private const int MaximumSourceDimension = 4096;
    private const int MaximumWidth = 1024;
    private const int MaximumHeight = 768;

    internal static (string RelativePath, string? ImportedPath) Select(string layoutDirectory, string selected)
    {
        string directory = Path.GetFullPath(layoutDirectory);
        const FileAttributes unsupported = FileAttributes.ReparsePoint | FileAttributes.Device;
        if ((File.GetAttributes(directory) & (FileAttributes.Directory | unsupported)) != FileAttributes.Directory)
            throw new IOException("Mapa postavitve mora biti običajna mapa projekta.");

        string relative = Path.GetRelativePath(directory, selected).Replace('\\', '/');
        if (string.Equals(Path.GetExtension(selected), ".svg", StringComparison.OrdinalIgnoreCase))
        {
            if (VisualMarkup.TryResolveWallpaperImagePath(directory, relative, out _))
            {
                ValidateSvg(directory, relative);
                return (relative, null);
            }

            using FileStream source = File.OpenRead(selected);
            if (source.Length > WallpaperSvg.MaximumSourceBytes)
                throw new IOException($"Datoteka SVG presega {WallpaperSvg.MaximumSourceBytes / (1024 * 1024)} MB.");
            var bytes = new byte[(int)source.Length];
            source.ReadExactly(bytes);
            if (source.ReadByte() != -1)
                throw new IOException("Datoteka SVG se je med uvozom spremenila.");
            return Import(directory, selected, ".svg", output => output.Write(bytes), filename => ValidateSvg(directory, filename));
        }

        if (VisualMarkup.TryResolveButtonImagePath(directory, relative, out string? existing))
        {
            try
            {
                BootPng.Load(existing);
                return (relative, null);
            }
            catch (NativeCompilationException)
            {
                // The Windows decoder can normalize a PNG that the guest decoder cannot load directly.
            }
        }

        using Bitmap bitmap = ReadNormalized(selected);
        return Import(directory, selected, ".png", output => bitmap.Save(output, ImageFormat.Png),
            filename => BootPng.Load(Path.Combine(directory, filename)));
    }

    private static (string RelativePath, string ImportedPath) Import(string directory, string selected, string extension,
        Action<Stream> write, Action<string> validate)
    {
        string stem = Path.GetFileNameWithoutExtension(selected);
        if (stem.Length > 120 || !ProjectEntries.IsValidName(stem) || !ProjectEntries.IsValidName(stem + extension))
            stem = "ozadje-namizja";

        for (int suffix = 1; ; suffix++)
        {
            string filename = suffix == 1 ? stem + extension :
                string.Create(CultureInfo.InvariantCulture, $"{stem}-{suffix}{extension}");
            string destination = Path.Combine(directory, filename);
            FileStream output;
            try { output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (EntryExists(destination)) { continue; }
            try
            {
                using (output)
                    write(output);
                validate(filename);
                return (filename, destination);
            }
            catch
            {
                RemoveUnappliedImport(destination);
                throw;
            }
        }
    }

    private static void ValidateSvg(string directory, string relative)
    {
        var root = new VisualDesignNode(0, VisualWidgetKind.Window, string.Empty, null, null, [])
        {
            Role = VisualWidgetRole.Desktop,
            WallpaperLayers = [new VisualWallpaperLayer(relative, 0, 0, 0, 32, 24)],
        };
        _ = FreestandingVisualLayout.LoadDesktopWallpaperPreview(LayoutPath(directory), root);
    }

    internal static (Bitmap? Image, string? Error) LoadPreview(string? directory, VisualDesignNode root)
    {
        if (directory is null || (root.BackgroundImage is null && root.WallpaperLayers.Count == 0))
            return (null, null);

        try
        {
            BootPng? image = FreestandingVisualLayout.LoadDesktopWallpaperPreview(LayoutPath(directory), root);
            return (image is null ? null : ToBitmap(image), null);
        }
        catch (Exception exception) when (IsImageError(exception))
        {
            return (null, exception.Message);
        }
    }

    private static string LayoutPath(string directory) => Path.Combine(directory, ProjectWorkspace.DesktopLayoutFileName);

    private static Bitmap ToBitmap(BootPng image)
    {
        var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        try
        {
            var bounds = new Rectangle(0, 0, image.Width, image.Height);
            BitmapData data = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bgra = new byte[image.Width * 4];
                for (int y = 0; y < image.Height; y++)
                {
                    ReadOnlySpan<byte> rgba = image.Pixels.AsSpan(y * bgra.Length, bgra.Length);
                    for (int i = 0; i < rgba.Length; i += 4)
                    {
                        bgra[i] = rgba[i + 2];
                        bgra[i + 1] = rgba[i + 1];
                        bgra[i + 2] = rgba[i];
                        bgra[i + 3] = rgba[i + 3];
                    }
                    Marshal.Copy(bgra, 0, data.Scan0 + y * data.Stride, bgra.Length);
                }
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static void RemoveUnappliedImport(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    internal static bool IsImageError(Exception exception) => exception is IOException or UnauthorizedAccessException or
        NativeCompilationException or ArgumentException or ExternalException or NotSupportedException;

    private static Bitmap ReadNormalized(string path)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length > MaximumSourceBytes)
            throw new IOException("Slikovna datoteka presega 32 MB.");

        try
        {
            using Image source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: false);
            if (source.Width > MaximumSourceDimension || source.Height > MaximumSourceDimension)
                throw new IOException("Slika je lahko široka in visoka največ 4096 slikovnih pik.");

            double scale = Math.Min(1, Math.Min((double)MaximumWidth / source.Width, (double)MaximumHeight / source.Height));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            try
            {
                using Graphics graphics = Graphics.FromImage(bitmap);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(source, new Rectangle(0, 0, width, height));
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
        catch (OutOfMemoryException exception)
        {
            throw new IOException("Slikovne datoteke ni bilo mogoče dekodirati.", exception);
        }
    }

    private static bool EntryExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }
}
