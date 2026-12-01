using System.Collections.ObjectModel;
using System.Security;
using System.Text.Json;

namespace ArcticC.Projects;

internal sealed class ProjectManifest
{
    private const string ManifestFileName = "arcticc.json";

    private ProjectManifest(
        string directoryPath,
        IReadOnlyDictionary<string, string> dependencies)
    {
        DirectoryPath = directoryPath;
        Dependencies = dependencies;
    }

    internal string DirectoryPath { get; }

    internal IReadOnlyDictionary<string, string> Dependencies { get; }

    internal static string? FindNearest(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ProjectManifestException("The manifest search directory cannot be empty.");

        try
        {
            string current = Path.GetFullPath(directory);
            while (true)
            {
                string candidate = Path.Combine(current, ManifestFileName);
                if (File.Exists(candidate))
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
        if (string.IsNullOrWhiteSpace(path))
            throw new ProjectManifestException("The project manifest path cannot be empty.");

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            throw new ProjectManifestException(
                $"Invalid project manifest path '{path}': {exception.Message}",
                innerException: exception);
        }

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

        try
        {
            int offset = bytes.Length >= 3 &&
                bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf
                ? 3
                : 0;
            using JsonDocument document = JsonDocument.Parse(bytes.AsMemory(offset));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw InvalidManifest(fullPath, "The root JSON value must be an object.");
            }

            string directoryPath = Path.GetDirectoryName(fullPath)
                ?? throw InvalidManifest(fullPath, "The manifest must have a parent directory.");
            var dependencies = new Dictionary<string, string>(StringComparer.Ordinal);
            bool foundDependencies = false;

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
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

            return new ProjectManifest(
                directoryPath,
                new ReadOnlyDictionary<string, string>(dependencies));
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
