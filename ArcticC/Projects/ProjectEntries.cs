namespace ArcticC.Projects;

internal static partial class ProjectEntries
{
    private const string SourceExtension = ".arcticc";

    internal static string CreateSourceFile(string directory, string name)
    {
        string path = GetNewPath(directory, GetEntryName(name, isFolder: false));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        return path;
    }

    internal static string CreateFolder(string directory, string name)
    {
        string path = GetNewPath(directory, GetEntryName(name, isFolder: true));
        string staging = Path.Combine(Path.GetDirectoryName(path)!, $".arcticc-folder-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            Directory.Move(staging, path);
        }
        catch
        {
            // A competing creation can make the destination unavailable after the initial check.
            try { Directory.Delete(staging); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            throw;
        }

        return path;
    }

    internal static string Rename(string sourcePath, string name, bool isFolder)
    {
        string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourcePath));
        string extension = string.Equals(Path.GetExtension(source), ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase)
            ? ProjectWorkspace.LayoutExtension : SourceExtension;
        string entryName = GetEntryName(name, isFolder, extension);
        string parent = Path.GetDirectoryName(source) ?? throw new IOException("Korena pogona ni mogoče preimenovati.");
        FileAttributes sourceAttributes = File.GetAttributes(source);
        if ((sourceAttributes & FileAttributes.ReparsePoint) != 0 ||
            ((sourceAttributes & FileAttributes.Directory) != 0) != isFolder)
            throw new IOException("Izbrani element se je spremenil. Osveži Raziskovalec in poskusi znova.");

        string originalName = Path.GetFileName(source);
        if (string.Equals(originalName, entryName, StringComparison.Ordinal))
            return source;

        string destination = Path.Combine(parent, entryName);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            // Case-insensitive lookups can report the source itself at the new spelling.
            var exactMatch = new EnumerationOptions { AttributesToSkip = 0, MatchCasing = MatchCasing.CaseSensitive };
            if (!string.Equals(originalName, entryName, StringComparison.OrdinalIgnoreCase) ||
                Directory.EnumerateFileSystemEntries(parent, entryName, exactMatch).Any())
                throw NameAlreadyExists(entryName);
        }

        if (isFolder)
            Directory.Move(source, destination);
        else
            File.Move(source, destination, overwrite: false);

        return destination;
    }

    internal static bool ContainsPath(string entryPath, string candidatePath, bool isFolder)
    {
        if (!isFolder)
        {
            return string.Equals(entryPath, candidatePath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        string relative = Path.GetRelativePath(entryPath, candidatePath);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    internal static bool IsValidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name[^1] is ' ' or '.' ||
            name.Any(character => character < ' ' || "<>:\"/\\|?*".Contains(character)))
            return false;

        int dot = name.IndexOf('.');
        string stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[^1]));
    }

    private static string GetEntryName(string name, bool isFolder, string extension = SourceExtension)
    {
        if (!IsValidName(name) || (!isFolder && string.Equals(name, extension, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException(isFolder ? "Vnesi veljavno ime mape." : "Vnesi veljavno ime datoteke.");

        return isFolder || name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
    }

    private static string GetNewPath(string directory, string name)
    {
        string parent = Path.GetFullPath(directory);
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("Izbrana nadrejena mapa ni dostopna.");

        string path = Path.Combine(parent, name);
        if (File.Exists(path) || Directory.Exists(path))
            throw NameAlreadyExists(name);

        return path;
    }

    private static IOException NameAlreadyExists(string name) =>
        new($"Datoteka ali mapa z imenom '{name}' že obstaja.");
}
