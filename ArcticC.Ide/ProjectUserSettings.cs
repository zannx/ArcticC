using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArcticC.Ide;

internal static class ProjectUserSettings
{
    internal static string? GetPath(string rootPath, string category)
    {
        string? localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localData) || !Path.IsPathFullyQualified(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localData))
            return null;

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath)).ToUpperInvariant();
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root)));
        return Path.Combine(localData, "ArcticC", category, key + ".json");
    }

    internal static bool TrySave<T>(string rootPath, string category, T settings, JsonSerializerOptions format)
    {
        string? pending = null;
        try
        {
            if (GetPath(rootPath, category) is not { } path)
                return false;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string staging = Path.ChangeExtension(path, $"{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                pending = staging;
                JsonSerializer.Serialize(stream, settings, format);
            }
            File.Move(staging, path, overwrite: true);
            pending = null;
            return true;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return false;
        }
        finally
        {
            if (pending is not null)
            {
                try { File.Delete(pending); }
                catch (Exception exception) when (IsFileError(exception)) { }
            }
        }
    }

    internal static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;
}
