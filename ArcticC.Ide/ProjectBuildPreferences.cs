using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArcticC.Compiler;

namespace ArcticC.Ide;

internal readonly record struct ProjectBuildPreferences(NativeArchitecture Architecture, bool Debug)
{
    private static readonly JsonSerializerOptions SettingsFormat = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter<NativeArchitecture>(allowIntegerValues: false) },
    };

    internal static ProjectBuildPreferences Read(string rootPath)
    {
        try
        {
            if (SettingsPath(rootPath) is not { } path)
                return default;

            // A writer may publish the next version while this stream reads the current one.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 4096)
                return default;

            ProjectBuildPreferences settings = JsonSerializer.Deserialize<ProjectBuildPreferences>(stream, SettingsFormat);
            return Enum.IsDefined(settings.Architecture) ? settings : default;
        }
        catch (Exception exception) when (IsSettingsError(exception) || exception is JsonException)
        {
            return default;
        }
    }

    internal bool TrySave(string rootPath)
    {
        string? pending = null;
        try
        {
            if (SettingsPath(rootPath) is not { } path)
                return false;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string staging = Path.ChangeExtension(path, $"{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                pending = staging;
                JsonSerializer.Serialize(stream, this, SettingsFormat);
            }
            File.Move(staging, path, overwrite: true);
            pending = null;
            return true;
        }
        catch (Exception exception) when (IsSettingsError(exception))
        {
            return false;
        }
        finally
        {
            if (pending is not null)
            {
                try { File.Delete(pending); }
                catch (Exception exception) when (IsSettingsError(exception)) { }
            }
        }
    }

    private static string? SettingsPath(string rootPath)
    {
        string? localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localData) || !Path.IsPathFullyQualified(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localData))
            return null;

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath)).ToUpperInvariant();
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root)));
        return Path.Combine(localData, "ArcticC", "build-preferences", key + ".json");
    }

    private static bool IsSettingsError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;
}
