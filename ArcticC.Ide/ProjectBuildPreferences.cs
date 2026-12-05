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
            if (ProjectUserSettings.GetPath(rootPath, "build-preferences") is not { } path)
                return default;

            // A writer may publish the next version while this stream reads the current one.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 4096)
                return default;

            ProjectBuildPreferences settings = JsonSerializer.Deserialize<ProjectBuildPreferences>(stream, SettingsFormat);
            return Enum.IsDefined(settings.Architecture) ? settings : default;
        }
        catch (Exception exception) when (ProjectUserSettings.IsFileError(exception) || exception is JsonException)
        {
            return default;
        }
    }

    internal bool TrySave(string rootPath) => ProjectUserSettings.TrySave(rootPath, "build-preferences", this, SettingsFormat);
}
