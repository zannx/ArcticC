using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArcticC.Tooling;

internal static class PackageFiles
{
    internal const int MaxBytes = 4 * 1024 * 1024;
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        NewLine = "\n"
    };

    internal static byte[] Encode<T>(T value)
    {
        byte[] bytes = Utf8.GetBytes(JsonSerializer.Serialize(value, Json) + "\n");
        if (bytes.Length > MaxBytes)
            throw new InvalidDataException("Package or metadata exceeds 4 MiB.");
        return bytes;
    }

    internal static T Decode<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(Text(bytes), Json) ?? throw new InvalidDataException("Expected a JSON object.");

    internal static string Text(byte[] bytes) =>
        Utf8.GetString(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes);

    internal static byte[] Read(string path)
    {
        using var stream = File.OpenRead(path);
        long length = stream.Length;
        if (length > MaxBytes)
            throw new InvalidDataException($"'{path}' exceeds 4 MiB.");
        byte[] bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // Only validated, relative package paths reach here. Check every component
    // under the user-selected root, including the final file and dangling links.
    internal static string Resolve(string root, string relative)
    {
        string path = root;
        foreach (string part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            try
            {
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new InvalidDataException($"Refusing to follow link or device '{path}'.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    internal static byte[]? Existing(string path) => File.Exists(path) ? Read(path) : null;

    // Publish a complete file in a single rename. A null original means create only.
    internal static void Save(string path, byte[] bytes, byte[]? original = null)
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".arcticc-pkg-{Guid.NewGuid():N}.tmp");
        bool ownsTemporary = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                stream.Write(bytes);
            }
            if (original != null)
            {
                if (!Read(path).AsSpan().SequenceEqual(original))
                    throw new IOException($"'{path}' changed while processing packages. Try again.");
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(path));
            }
            File.Move(temporary, path, overwrite: original != null);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
                File.Delete(temporary);
        }
    }
}
