using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArcticC.Projects;

internal sealed class FreestandingDiskImage : IDisposable
{
    internal const int ImageSize = 1024 * 1024;
    private const uint LegacyVersion = 1;
    private const uint ChecksummedVersion = 2;
    private const int SectorSize = 512;
    private const int CatalogSlots = 64;
    private const int RecordChecksumOffset = 12;
    private const uint EmptyRecordChecksum = 0xB2AA7578; // IEEE CRC-32 of a zero-filled sector.
    private const string FileNode = "arcticc-storage-file";
    private const string RawNode = "arcticc-storage";
    private static ReadOnlySpan<byte> Magic => "ARCTICFS"u8;

    private readonly FileStream lease;

    private FreestandingDiskImage(string imagePath, FileStream lease)
    {
        ImagePath = imagePath;
        this.lease = lease;
    }

    internal string ImagePath { get; }

    internal static string ResolveProjectPath(string root, string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath) || configuredPath[0] is '/' or '\\' ||
            Path.IsPathRooted(configuredPath))
            throw new ArgumentException("The storage image must be a relative file inside the project.");

        string[] entries = configuredPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        string[] parts = entries.Where(entry => entry != ".").ToArray();
        if (parts.Length == 0 || parts.Any(part => !ProjectEntries.IsValidName(part)) ||
            configuredPath[^1] is '/' or '\\')
            throw new ArgumentException("The storage image must be a relative file inside the project.");

        return Path.GetFullPath(Path.Combine(parts), root);
    }

    internal static string Initialize(string path)
    {
        string image = ValidateLocation(path);
        CreateFile(image, LegacyVersion);
        return image;
    }

    internal static FreestandingDiskImage? Prepare(string? path)
    {
        if (path is null)
            return null;

        string image = ValidateLocation(path);
        FileStream lease = AcquireLease(image);
        try
        {
            try
            {
                ValidateFile(image);
            }
            catch (FileNotFoundException)
            {
                try { CreateFile(image, ChecksummedVersion); }
                catch (IOException) when (File.Exists(image)) { }
                ValidateFile(image);
            }
            return new FreestandingDiskImage(image, lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal static FreestandingDiskImage? PrepareDebugCopy(string? sourcePath, string destination)
    {
        if (sourcePath is null)
            return null;

        string source = ValidateLocation(sourcePath);
        string copy = ValidateLocation(destination);
        if (string.Equals(source, copy, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("The debug disk must use a separate path from the project storage.");

        FileStream? original = null;
        try { original = OpenDetachedReader(source); }
        catch (FileNotFoundException) { }
        if (original is null)
            CreateFile(copy, ChecksummedVersion);
        else
        {
            using (original)
            {
                using var output = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                original.CopyTo(output);
            }
        }
        return Prepare(copy);
    }

    internal static byte[] ReadDetachedSnapshot(string path)
    {
        string image = ValidateLocation(path);
        using FileStream stream = OpenDetachedReader(image);
        var bytes = new byte[ImageSize];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static FileStream OpenDetachedReader(string image)
    {
        RequireRegularFile(image);
        FileStream file;
        try { file = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (IOException exception) when ((exception.HResult & 0xFFFF) is 32 or 33)
        {
            throw new IOException("The ArcticFS image is in use. Stop the virtual machine before making a snapshot.", exception);
        }
        try
        {
            ValidateFile(file, image);
            file.Position = 0;
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose() => lease.Dispose();

    internal void AppendQemuArguments(ICollection<string> arguments)
    {
        ObjectDisposedException.ThrowIf(!lease.CanRead, this);
        arguments.Add("-blockdev");
        arguments.Add(JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["driver"] = "file",
            ["node-name"] = FileNode,
            ["filename"] = ImagePath,
        }));
        arguments.Add("-blockdev");
        arguments.Add(JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["driver"] = "raw",
            ["node-name"] = RawNode,
            ["file"] = FileNode,
        }));
        arguments.Add("-device");
        arguments.Add($"ide-hd,drive={RawNode},bus=ide.0,unit=0");
    }

    internal static bool MatchesQemuAttachment(JsonElement device, string imagePath)
    {
        // QMP describes attached media through BlockInfo.inserted, independent of the qdev path.
        if (device.ValueKind != JsonValueKind.Object ||
            !device.TryGetProperty("inserted", out JsonElement inserted) || inserted.ValueKind != JsonValueKind.Object ||
            !MatchesString(inserted, "node-name", RawNode) || !MatchesString(inserted, "drv", "raw") ||
            !inserted.TryGetProperty("file", out JsonElement file) || file.ValueKind != JsonValueKind.String ||
            inserted.TryGetProperty("backing_file", out _) ||
            !inserted.TryGetProperty("backing_file_depth", out JsonElement depth) || depth.ValueKind != JsonValueKind.Number ||
            !depth.TryGetInt32(out int backingDepth) || backingDepth != 0 ||
            !inserted.TryGetProperty("image", out JsonElement image) || image.ValueKind != JsonValueKind.Object ||
            !image.TryGetProperty("virtual-size", out JsonElement size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt64(out long virtualSize) || virtualSize != ImageSize)
            return false;

        string? reportedPath = file.GetString();
        if (OperatingSystem.IsWindows())
            reportedPath = reportedPath?.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return string.Equals(reportedPath, imagePath, StringComparison.Ordinal);
    }

    private static bool MatchesString(JsonElement obj, string property, string expected) =>
        obj.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.ValueEquals(expected);

    private static string ValidateLocation(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Specify a local storage image filename.", nameof(path));
        if (OperatingSystem.IsWindows() && Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path))
            throw UnsafePath(path);

        string fullPath = Path.GetFullPath(path);
        string root = Path.GetPathRoot(fullPath)!;
        if (OperatingSystem.IsWindows() && (root.Length != 3 || root[1] != ':' ||
            !char.IsAsciiLetter(root[0]) || new DriveInfo(root).DriveType == DriveType.Network))
            throw UnsafePath(path);

        string relative = fullPath[root.Length..];
        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        if (parts.Any(part => !ProjectEntries.IsValidName(part)))
            throw UnsafePath(path);

        string directory = root;
        foreach (string part in parts[..^1])
        {
            directory = Path.Combine(directory, part);
            FileAttributes attributes = File.GetAttributes(directory);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                (attributes & FileAttributes.Directory) == 0)
                throw UnsafePath(path);
        }
        return fullPath;
    }

    private static void CreateFile(string image, uint version)
    {
        if (File.Exists(image) || Directory.Exists(image))
            throw new IOException($"The storage image already exists: '{image}'.");

        // Stage beside the image and publish without overwrite so a failed init leaves no partial disk.
        string directory = Path.GetDirectoryName(image)!;
        string staging = Path.Combine(directory, $".arcticc-disk-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                Span<byte> header = stackalloc byte[Magic.Length + sizeof(uint)];
                Magic.CopyTo(header);
                BinaryPrimitives.WriteUInt32LittleEndian(header[Magic.Length..], version);
                file.Write(header);
                file.SetLength(ImageSize);
                if (version == ChecksummedVersion)
                {
                    Span<byte> checksum = stackalloc byte[sizeof(uint)];
                    BinaryPrimitives.WriteUInt32LittleEndian(checksum, EmptyRecordChecksum);
                    for (int slot = 1; slot <= CatalogSlots; slot++)
                    {
                        file.Position = slot * SectorSize + RecordChecksumOffset;
                        file.Write(checksum);
                    }
                }
                file.Flush(flushToDisk: true);
            }
            File.Move(staging, image, overwrite: false);
        }
        finally
        {
            if (created)
            {
                try { File.Delete(staging); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static FileStream AcquireLease(string image)
    {
        // All IDE processes use the same empty reservation file. Leave it in place after closing:
        // an unlink during handoff could let two guests lock different inodes for the same image.
        string filename = Path.GetFileName(image);
        if (OperatingSystem.IsWindows())
            filename = filename.ToUpperInvariant();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(filename)));
        string path = Path.Combine(Path.GetDirectoryName(image)!, $".arcticc-storage-{key}.lock");
        try { RequireRegularFile(path); }
        catch (FileNotFoundException) { }

        FileStream stream;
        try { stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException exception)
        {
            throw new IOException($"Could not lock storage image '{image}'. Close any other ArcticC preview using it.", exception);
        }

        try
        {
            if (stream.Length != 0)
                throw new IOException($"The storage reservation path contains existing data: '{path}'.");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static void ValidateFile(string image)
    {
        RequireRegularFile(image);
        var metadata = new FileInfo(image);
        if (metadata.Length != ImageSize)
            throw new IOException($"The storage image must be exactly {ImageSize} bytes: '{image}'.");

        using FileStream file = new(image, FileMode.Open, FileAccess.Read, FileShare.Read);
        ValidateFile(file, image);
    }

    private static void ValidateFile(FileStream file, string image)
    {
        Span<byte> header = stackalloc byte[Magic.Length + sizeof(uint)];
        if (file.Length != ImageSize || file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length ||
            !header[..Magic.Length].SequenceEqual(Magic) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[Magic.Length..]) is not (LegacyVersion or ChecksummedVersion))
            throw new IOException($"The storage image is not a supported ArcticC volume (version 1 or 2): '{image}'.");
    }

    private static void RequireRegularFile(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw UnsafePath(path);
    }

    private static IOException UnsafePath(string path) => new($"The storage image must be a regular local file: '{path}'.");
}
