using System.Text.Json;
using System.Text.Json.Serialization;
using ArcticC.Compiler;

namespace ArcticC.Ide;

internal enum ProjectRunTarget { Interpreter, NativeDebug, NativeBuild, Tests, HostedBrowser, Qemu, SystemBrowser, KernelDebug }

internal sealed record ProjectRunProfile(string Name, string? Entry, string? WorkingDirectory, string[] Arguments,
    ProjectRunTarget Target = ProjectRunTarget.Interpreter, NativeArchitecture? Architecture = null, bool? DebugBuild = null)
{
    internal bool UsesEntry => Target is ProjectRunTarget.Interpreter or ProjectRunTarget.NativeDebug or ProjectRunTarget.NativeBuild or ProjectRunTarget.Tests;
    internal bool UsesRuntimeArguments => Target is ProjectRunTarget.Interpreter or ProjectRunTarget.NativeDebug;
    internal bool UsesNativeArchitecture => Target is ProjectRunTarget.NativeDebug or ProjectRunTarget.NativeBuild;

    internal bool TryResolve(string root, out string? entryPath, out string workingDirectory)
    {
        entryPath = null;
        workingDirectory = root;
        return (!UsesEntry || Entry is null || ResolveRelative(root, Entry, out entryPath) &&
                    (Target == ProjectRunTarget.Tests || string.Equals(Path.GetExtension(entryPath), ".arcticc", StringComparison.OrdinalIgnoreCase))) &&
               (!UsesRuntimeArguments || WorkingDirectory is null || ResolveRelative(root, WorkingDirectory, out workingDirectory));
    }

    private static bool ResolveRelative(string root, string value, out string path)
    {
        path = root;
        try
        {
            if (value.Length == 0 || Path.IsPathRooted(value))
                return false;
            path = Path.GetFullPath(value, root);
            string relative = Path.GetRelativePath(root, path);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        catch (Exception exception) when (ProjectUserSettings.IsFileError(exception))
        {
            return false;
        }
    }

    internal bool HasValidArguments => Arguments is { Length: <= 128 } &&
        Arguments.All(argument => argument is { Length: <= 4096 } && !argument.Contains('\0')) &&
        (Target != ProjectRunTarget.NativeDebug || Arguments.All(argument => !argument.Contains('\r') && !argument.Contains('\n'))) &&
        Arguments.Sum(argument => argument.Length + 1) <= 8192;

    internal bool HasValidName => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 64 && Name.All(character => !char.IsControl(character));

    internal static string TargetLabel(ProjectRunTarget target) => target switch
    {
        ProjectRunTarget.Interpreter => "Interpreter",
        ProjectRunTarget.NativeDebug => "Razhroščevanje z GDB",
        ProjectRunTarget.NativeBuild => "Gradnja .exe",
        ProjectRunTarget.Tests => "Testi",
        ProjectRunTarget.HostedBrowser => "Spletna aplikacija",
        ProjectRunTarget.Qemu => "Okno QEMU",
        ProjectRunTarget.SystemBrowser => "ArcticC OS v brskalniku",
        ProjectRunTarget.KernelDebug => "Jedro x86 · GDB",
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };
}

internal sealed record ProjectRunProfiles(string? Selected, ProjectRunProfile[] Profiles)
{
    internal const int MaximumProfiles = 32;
    private const string Category = "run-profiles";
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    internal static ProjectRunProfiles Empty { get; } = new(null, []);

    internal ProjectRunProfile? Active => Profiles.FirstOrDefault(profile => NameMatches(profile.Name, Selected));

    internal static ProjectRunProfiles Read(string root)
    {
        try
        {
            if (ProjectUserSettings.GetPath(root, Category) is not { } path)
                return Empty;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 2 * 1024 * 1024 || JsonSerializer.Deserialize<ProjectRunProfiles>(stream, Format) is not { Profiles: { } saved } data)
                return Empty;

            ProjectRunProfile[] valid = saved.Take(MaximumProfiles)
                .Where(profile => profile is not null && Enum.IsDefined(profile.Target) &&
                    (profile.Architecture is null || Enum.IsDefined(profile.Architecture.Value)) &&
                    profile.HasValidName && profile.HasValidArguments && profile.TryResolve(root, out _, out _))
                .DistinctBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            return new ProjectRunProfiles(data.Selected, valid);
        }
        catch (Exception exception) when (ProjectUserSettings.IsFileError(exception) || exception is JsonException)
        {
            return Empty;
        }
    }

    internal bool TrySave(string root) => ProjectUserSettings.TrySave(root, Category, this, Format);

    internal static bool NameMatches(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
