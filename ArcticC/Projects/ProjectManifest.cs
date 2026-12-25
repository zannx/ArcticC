using System.Collections.ObjectModel;
using System.Security;
using System.Text;
using System.Text.Json;

namespace ArcticC.Projects;

internal sealed class ProjectManifest
{
    internal const string ManifestFileName = "arcticc.json";

    private ProjectManifest(
        string directoryPath,
        IReadOnlyDictionary<string, string> dependencies,
        IReadOnlyDictionary<string, string> packages,
        IReadOnlyDictionary<string, string> applications,
        bool isFreestanding,
        string? storageImagePath)
    {
        DirectoryPath = directoryPath;
        Dependencies = dependencies;
        Packages = packages;
        Applications = applications;
        IsFreestanding = isFreestanding;
        StorageImagePath = storageImagePath;
    }

    internal string DirectoryPath { get; }

    internal IReadOnlyDictionary<string, string> Dependencies { get; }
    internal IReadOnlyDictionary<string, string> Packages { get; }
    internal IReadOnlyDictionary<string, string> Applications { get; }
    internal bool IsFreestanding { get; }
    internal string? StorageImagePath { get; }

    internal static string? FindNearest(string directory, Func<string, bool>? manifestExists = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ProjectManifestException("The manifest search directory cannot be empty.");

        try
        {
            string current = Path.GetFullPath(directory);
            while (true)
            {
                string candidate = Path.Combine(current, ManifestFileName);
                if (manifestExists?.Invoke(candidate) ?? File.Exists(candidate))
                    return candidate;

                DirectoryInfo? parent = Directory.GetParent(current);
                if (parent is null)
                    return null;
                current = parent.FullName;
            }
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            throw new ProjectManifestException(
                $"Could not search for '{ManifestFileName}' from '{directory}': {exception.Message}",
                innerException: exception);
        }
    }

    internal static ProjectManifest Load(string path)
    {
        string fullPath = GetManifestPath(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(fullPath);
        }
        catch (Exception exception) when (IsReadException(exception))
        {
            throw new ProjectManifestException(
                $"Could not read project manifest '{fullPath}': {exception.Message}",
                fullPath,
                exception);
        }

        return ParseCore(bytes, fullPath);
    }

    internal static ProjectManifest Parse(string source, string path) =>
        Parse(Encoding.UTF8.GetBytes(source), path);

    internal static ProjectManifest Parse(ReadOnlyMemory<byte> source, string path) =>
        ParseCore(source, GetManifestPath(path));

    private static string GetManifestPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ProjectManifestException("The project manifest path cannot be empty.");

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            throw new ProjectManifestException(
                $"Invalid project manifest path '{path}': {exception.Message}",
                innerException: exception);
        }
    }

    private static ProjectManifest ParseCore(ReadOnlyMemory<byte> source, string fullPath)
    {
        try
        {
            int offset = source.Span.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0;
            using JsonDocument document = JsonDocument.Parse(source[offset..]);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw InvalidManifest(fullPath, "The root JSON value must be an object.");
            }

            string directoryPath = Path.GetDirectoryName(fullPath)
                ?? throw InvalidManifest(fullPath, "The manifest must have a parent directory.");
            bool isFreestanding = document.RootElement.TryGetProperty("target", out JsonElement target) &&
                target.ValueKind == JsonValueKind.String && target.ValueEquals("freestanding");
            var dependencies = new Dictionary<string, string>(StringComparer.Ordinal);
            var packages = new Dictionary<string, string>(StringComparer.Ordinal);
            var applications = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool foundDependencies = false;
            bool foundPackages = false;
            bool foundApplications = false;
            string? storageImagePath = null;

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("packages"))
                {
                    if (foundPackages || property.Value.ValueKind != JsonValueKind.Object)
                        throw InvalidManifest(fullPath, "The 'packages' property must be a single object.");
                    foundPackages = true;
                    foreach (JsonProperty package in property.Value.EnumerateObject())
                    {
                        try
                        {
                            PackageId id = PackageId.Parse(package.Name, package.Value.GetString());
                            if (!dependencies.TryAdd(id.Name, id.EntryPath(directoryPath)))
                                throw InvalidManifest(fullPath, $"Dependency '{id.Name}' is specified more than once.");
                            packages.Add(id.Name, id.Version);
                        }
                        catch (InvalidDataException exception)
                        {
                            throw InvalidManifest(fullPath, exception.Message, exception);
                        }
                    }
                    continue;
                }

                if (string.Equals(property.Name, "applications", StringComparison.Ordinal))
                {
                    if (foundApplications)
                        throw InvalidManifest(fullPath, "The 'applications' property may only appear once.");
                    if (!isFreestanding)
                        throw InvalidManifest(fullPath, "The 'applications' property requires a freestanding project.");
                    foundApplications = true;
                    ReadApplications(fullPath, directoryPath, property.Value, applications);
                    continue;
                }

                if (string.Equals(property.Name, "storage", StringComparison.Ordinal))
                {
                    if (storageImagePath is not null)
                        throw InvalidManifest(fullPath, "The 'storage' property may only appear once.");
                    if (property.Value.ValueKind != JsonValueKind.String)
                        throw InvalidManifest(fullPath, "The 'storage' property must be a relative file path.");

                    try
                    {
                        storageImagePath = FreestandingDiskImage.ResolveProjectPath(directoryPath, property.Value.GetString()!);
                    }
                    catch (Exception exception) when (IsPathException(exception))
                    {
                        throw InvalidManifest(fullPath, exception.Message, exception);
                    }
                    continue;
                }

                if (!string.Equals(property.Name, "dependencies", StringComparison.Ordinal))
                    continue;
                if (foundDependencies)
                {
                    throw InvalidManifest(
                        fullPath,
                        "The 'dependencies' property may only appear once.");
                }

                foundDependencies = true;
                if (property.Value.ValueKind != JsonValueKind.Object)
                {
                    throw InvalidManifest(
                        fullPath,
                        "The 'dependencies' property must be an object.");
                }

                foreach (JsonProperty dependency in property.Value.EnumerateObject())
                {
                    string name = dependency.Name;
                    if (name.Length == 0)
                        throw InvalidManifest(fullPath, "Dependency names cannot be empty.");
                    if (dependencies.ContainsKey(name))
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' is specified more than once.");
                    }
                    if (dependency.Value.ValueKind != JsonValueKind.String)
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' must map to a string path.");
                    }

                    string? requestedPath = dependency.Value.GetString();
                    if (string.IsNullOrEmpty(requestedPath))
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' must map to a nonempty path.");
                    }
                    string extension;
                    try
                    {
                        extension = Path.GetExtension(requestedPath);
                    }
                    catch (Exception exception) when (IsPathException(exception))
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' has an invalid path '{requestedPath}': " +
                            exception.Message,
                            exception);
                    }
                    if (!string.Equals(
                        extension,
                        ".arcticc",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' must use the '.arcticc' extension.");
                    }

                    string dependencyPath;
                    try
                    {
                        dependencyPath = Path.GetFullPath(requestedPath, directoryPath);
                    }
                    catch (Exception exception) when (IsPathException(exception))
                    {
                        throw InvalidManifest(
                            fullPath,
                            $"Dependency '{name}' has an invalid path '{requestedPath}': " +
                            exception.Message,
                            exception);
                    }

                    dependencies.Add(name, dependencyPath);
                }
            }

            if (storageImagePath is not null && !isFreestanding)
                throw InvalidManifest(fullPath, "The 'storage' property requires a freestanding project.");

            return new ProjectManifest(directoryPath, new ReadOnlyDictionary<string, string>(dependencies),
                new ReadOnlyDictionary<string, string>(packages),
                new ReadOnlyDictionary<string, string>(applications), isFreestanding, storageImagePath);
        }
        catch (ProjectManifestException)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw InvalidManifest(fullPath, exception.Message, exception);
        }
        catch (InvalidOperationException exception)
        {
            throw InvalidManifest(fullPath, exception.Message, exception);
        }
    }

    private static void ReadApplications(string manifestPath, string directoryPath, JsonElement value,
        Dictionary<string, string> applications)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw InvalidManifest(manifestPath, "The 'applications' property must be an object.");

        foreach (JsonProperty application in value.EnumerateObject())
        {
            string name = application.Name;
            if (applications.ContainsKey(name))
                throw InvalidManifest(manifestPath, $"Application '{name}' is specified more than once.");
            if (!IsProcessApplicationName(name))
                throw InvalidManifest(manifestPath, $"Application '{name}' must start with a lowercase ASCII letter and use only lowercase letters, digits, '-' or '_'.");
            if (name is "hello" or "isolation" or "fault" or "readonly" or "io" or "timeout")
                throw InvalidManifest(manifestPath, $"Application name '{name}' is reserved for a built-in process.");
            if (application.Value.ValueKind != JsonValueKind.String)
                throw InvalidManifest(manifestPath, $"Application '{name}' must map to a source file path.");

            string source = ResolveApplicationSource(manifestPath, directoryPath, name, application.Value.GetString()!);
            applications.Add(name, source);
        }
    }

    internal static bool IsProcessApplicationName(string name) =>
        name.Length > 0 && name[0] is >= 'a' and <= 'z' &&
        name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static string ResolveApplicationSource(string manifestPath, string directoryPath, string name, string configuredPath)
    {
        string[] entries = configuredPath.Split('/', '\\');
        if (!entries.All(ProjectEntries.IsValidName) ||
            !string.Equals(Path.GetExtension(entries[^1]), ".arcticc", StringComparison.OrdinalIgnoreCase))
            throw InvalidManifest(manifestPath, $"Application '{name}' must use a relative '.arcticc' path inside the project.");

        const FileAttributes unsupported = FileAttributes.ReparsePoint | FileAttributes.Device;
        string path = directoryPath;
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | unsupported)) != FileAttributes.Directory)
                throw InvalidManifest(manifestPath, $"Application '{name}' requires an ordinary project directory.");

            for (int index = 0; index < entries.Length; index++)
            {
                path = Path.Combine(path, entries[index]);
                FileAttributes attributes = File.GetAttributes(path);
                bool isDirectory = (attributes & FileAttributes.Directory) != 0;
                if ((attributes & unsupported) != 0 || isDirectory != (index < entries.Length - 1))
                    throw InvalidManifest(manifestPath, $"Application '{name}' must use an ordinary source file inside the project.");
            }
        }
        catch (Exception exception) when (IsReadException(exception))
        {
            throw InvalidManifest(manifestPath, $"Could not inspect application '{name}' source '{path}': {exception.Message}", exception);
        }

        return path;
    }

    private static ProjectManifestException InvalidManifest(
        string path,
        string message,
        Exception? innerException = null) =>
        new($"Project manifest '{path}' is invalid: {message}", path, innerException);

    private static bool IsPathException(Exception exception) =>
        exception is ArgumentException or NotSupportedException or PathTooLongException or
            SecurityException;

    private static bool IsReadException(Exception exception) =>
        IsPathException(exception) || exception is IOException or UnauthorizedAccessException;
}

internal sealed class ProjectManifestException : Exception
{
    internal ProjectManifestException(
        string message,
        string? filePath = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    internal string? FilePath { get; }
}
