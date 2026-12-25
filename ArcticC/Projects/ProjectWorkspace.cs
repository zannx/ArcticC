using System.Security;

namespace ArcticC.Projects;

internal enum ProjectTemplate
{
    ConsoleApplication,
    Empty,
    VisualApplication,
    FreestandingSystem,
    Game,
    Desktop,
    Microcontroller,
    Modular,
}

internal sealed class ProjectWorkspace
{
    internal const string MainFileName = "main.arcticc";
    internal const string LayoutFileName = "layout.arcticui";
    internal const string BootLayoutFileName = "boot.arcticui";
    internal const string BootArtworkFileName = "boot-artwork.pgm";
    internal const string DesktopLayoutFileName = "desktop.arcticui";
    internal const string LayoutExtension = ".arcticui";
    internal const string SourceDirectoryName = "src";
    internal const string VisualDirectoryName = "ui";
    private const string SourceExtension = ".arcticc";
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private const string StarterSource = "print(\"Živjo iz ArcticC!\\n\");\n";
    private const string VisualSource = """
        func SayHello(input) {
            if (input == "") {
                return "Živjo iz ArcticC!";
            }
            return "Živjo, " + input + "!";
        }
        """ + "\n";
    private const string VisualLayout = """
        <Window Title="Pozdrav iz ArcticC">
            <StackPanel>
                <TextBlock Text="Vnesi svoje ime in klikni Pozdravi." />
                <TextBox Name="input" Label="Tvoje ime" Placeholder="Ana" />
                <Button Text="Pozdravi" Click="SayHello" />
            </StackPanel>
        </Window>
        """ + "\n";
    private const string SystemTemplateResource = "ArcticC.SystemTemplate.";
    private static readonly string[] SystemTemplateAssetDirectories = ["icons", "wallpaper"];
    private static readonly TemplateFile[] SystemTemplateFiles = typeof(ProjectWorkspace).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(SystemTemplateResource, StringComparison.Ordinal))
        .Select(name => new TemplateFile(name, SystemTemplateDestination(name[SystemTemplateResource.Length..])))
        .ToArray();

    private sealed record TemplateFile(string ResourceName, string RelativePath);

    private ProjectWorkspace(string rootPath, string manifestPath, string? startupSourcePath, bool isFreestanding)
    {
        RootPath = rootPath;
        ManifestPath = manifestPath;
        StartupSourcePath = startupSourcePath;
        IsFreestanding = isFreestanding;
    }

    internal string RootPath { get; }
    internal string ManifestPath { get; }
    internal string? StartupSourcePath { get; }
    internal bool IsFreestanding { get; }
    internal string Name => Path.GetFileName(RootPath) is { Length: > 0 } name ? name : RootPath;

    internal static string? FindSourcePath(string root) => FindProjectFile(root, SourceDirectoryName, MainFileName);

    internal static string ResolveEntry(string path)
    {
        string entry = !Directory.Exists(path) ? path :
            FindSourcePath(path) ?? throw new FileNotFoundException($"Expected main.arcticc or src/main.arcticc in '{path}'.");
        // Windows TEMP may contain an 8.3 alias. Match the native compiler's
        // absolute source name while preserving relative CLI diagnostics.
        return OperatingSystem.IsWindows() && Path.IsPathFullyQualified(entry) ? Path.GetFullPath(entry) : entry;
    }

    internal static string SourceFilePath(string root) => FindSourcePath(root) ??
        (Directory.Exists(Path.Combine(root, SourceDirectoryName)) || Directory.Exists(Path.Combine(root, VisualDirectoryName))
            ? Path.Combine(root, SourceDirectoryName, MainFileName) : Path.Combine(root, MainFileName));

    internal static string? FindVisualFile(string root, string fileName) => FindProjectFile(root, VisualDirectoryName, fileName);

    internal static string VisualFilePath(string root, string fileName) => FindVisualFile(root, fileName) ??
        (Directory.Exists(Path.Combine(root, VisualDirectoryName))
            ? Path.Combine(root, VisualDirectoryName, fileName) : Path.Combine(root, fileName));

    internal static string? FindProcessSourcePath(string layoutPath) =>
        FindCompanionFile(layoutPath, SourceExtension, VisualDirectoryName, SourceDirectoryName, useSplitDefault: false);

    internal static string ProcessSourcePath(string layoutPath) =>
        FindCompanionFile(layoutPath, SourceExtension, VisualDirectoryName, SourceDirectoryName, useSplitDefault: true)!;

    internal static string? FindProcessLayoutPath(string sourcePath) =>
        FindCompanionFile(sourcePath, LayoutExtension, SourceDirectoryName, VisualDirectoryName, useSplitDefault: false);

    private static string? FindProjectFile(string root, string directory, string fileName)
    {
        string flat = Path.Combine(root, fileName);
        if (File.Exists(flat))
            return flat;

        string split = Path.Combine(root, directory, fileName);
        return File.Exists(split) ? split : null;
    }

    private static string? FindCompanionFile(string path, string extension, string from, string to, bool useSplitDefault)
    {
        string adjacent = Path.ChangeExtension(Path.GetFullPath(path), extension);
        if (File.Exists(adjacent))
            return adjacent;

        string? split = FindSplitCompanionPath(adjacent, from, to);
        if (split is not null && File.Exists(split))
            return split;
        return useSplitDefault ? split ?? adjacent : null;
    }

    private static string? FindSplitCompanionPath(string adjacent, string from, string to)
    {
        string? standaloneCompanion = null;
        for (DirectoryInfo? directory = Directory.GetParent(adjacent); directory is not null; directory = directory.Parent)
        {
            string root = directory.FullName;
            if (File.Exists(Path.Combine(root, ProjectManifest.ManifestFileName)))
            {
                string relative = Path.GetRelativePath(Path.Combine(root, from), adjacent);
                bool outside = Path.IsPathRooted(relative) || relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                return outside ? null : Path.Combine(root, to, relative);
            }

            if (standaloneCompanion is null && string.Equals(directory.Name, from, PathComparison) && directory.Parent is { } parent)
            {
                string relative = Path.GetRelativePath(root, adjacent);
                standaloneCompanion = Path.Combine(parent.FullName, to, relative);
            }
        }
        return standaloneCompanion;
    }

    internal static ProjectWorkspace Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ProjectManifestException("Izberi mapo projekta ali datoteko arcticc.json.");

        try
        {
            string fullPath = Path.GetFullPath(path);
            string manifestPath = Directory.Exists(fullPath)
                ? Path.Combine(fullPath, ProjectManifest.ManifestFileName)
                : fullPath;
            if (!string.Equals(Path.GetFileName(manifestPath), ProjectManifest.ManifestFileName, PathComparison))
                throw new ProjectManifestException("Izberi mapo projekta ali datoteko arcticc.json.", fullPath);

            var manifest = ProjectManifest.Load(manifestPath);
            string root = manifest.DirectoryPath;
            string? desktop = manifest.IsFreestanding ? FindVisualFile(root, DesktopLayoutFileName) : null;
            string? startup = desktop ?? FindVisualFile(root, LayoutFileName) ?? FindSourcePath(root);
            return new ProjectWorkspace(root, manifestPath, startup, manifest.IsFreestanding);
        }
        catch (Exception exception) when (IsFileOperationError(exception))
        {
            throw new ProjectManifestException($"Projekta ni bilo mogoče odpreti. {exception.Message}", path, exception);
        }
    }

    internal static ProjectWorkspace Create(string parentDirectory, string name, ProjectTemplate template, bool github = false)
    {
        if (string.IsNullOrWhiteSpace(parentDirectory))
            throw new ProjectManifestException("Izberi mapo, v kateri želiš ustvariti projekt.");
        if (!ProjectEntries.IsValidName(name))
            throw new ProjectManifestException("Vnesi veljavno ime mape za projekt.");

        string? starterSource = template switch
        {
            ProjectTemplate.ConsoleApplication => StarterSource,
            ProjectTemplate.Empty => null,
            ProjectTemplate.VisualApplication => VisualSource,
            ProjectTemplate.FreestandingSystem or ProjectTemplate.Game or ProjectTemplate.Desktop or ProjectTemplate.Modular or
                ProjectTemplate.Microcontroller => null,
            _ => throw new ArgumentOutOfRangeException(nameof(template)),
        };
        bool isFreestanding = template == ProjectTemplate.FreestandingSystem;
        TemplateFile[]? files = null;
        string? destination = null;
        string? staging = null;
        try
        {
            string parent = Path.GetFullPath(parentDirectory);
            if (!Directory.Exists(parent))
                throw new ProjectManifestException("Izbrana nadrejena mapa ni dostopna.", parent);

            destination = Path.Combine(parent, name);
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new ProjectManifestException($"Ime projekta že obstaja.\n\n{destination}", destination);

            string stagingPath = Path.Combine(parent, $".arcticc-project-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingPath);
            staging = stagingPath;
            string? startupSourcePath = null;
            if (isFreestanding)
            {
                files = SystemTemplateFiles;
                WriteTemplate(staging, files, [ProjectManifest.ManifestFileName, Path.Combine(SourceDirectoryName, MainFileName),
                    Path.Combine(VisualDirectoryName, LayoutFileName), Path.Combine(VisualDirectoryName, BootLayoutFileName),
                    Path.Combine(VisualDirectoryName, DesktopLayoutFileName)]);
                startupSourcePath = Path.Combine(destination, VisualDirectoryName, DesktopLayoutFileName);
            }
            else if (template is ProjectTemplate.Game or ProjectTemplate.Desktop or ProjectTemplate.Microcontroller or ProjectTemplate.Modular)
            {
                files = StarterFiles(template, github);
                string entry = template == ProjectTemplate.Desktop ? LayoutFileName : MainFileName;
                WriteTemplate(staging, files);
                startupSourcePath = Path.Combine(destination, entry);
            }
            else
            {
                WriteNewFile(Path.Combine(staging, ProjectManifest.ManifestFileName), "{\n  \"dependencies\": {}\n}\n");
                if (starterSource is not null)
                {
                    WriteNewFile(Path.Combine(staging, MainFileName), starterSource);
                    startupSourcePath = Path.Combine(destination, MainFileName);
                }
                if (template == ProjectTemplate.VisualApplication)
                {
                    WriteNewFile(Path.Combine(staging, LayoutFileName), VisualLayout);
                    startupSourcePath = Path.Combine(destination, LayoutFileName);
                }
            }
            Directory.Move(staging, destination);
            staging = null;

            return new ProjectWorkspace(destination, Path.Combine(destination, ProjectManifest.ManifestFileName),
                startupSourcePath, isFreestanding);
        }
        catch (Exception exception) when (IsFileOperationError(exception))
        {
            throw new ProjectManifestException($"Projekta ni bilo mogoče ustvariti. {exception.Message}",
                destination ?? parentDirectory, exception);
        }
        finally
        {
            if (staging is not null)
                RemoveStagingDirectory(staging, files);
        }
    }

    private static void WriteNewFile(string path, string contents)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(stream);
        writer.Write(contents);
    }

    private static TemplateFile[] StarterFiles(ProjectTemplate template, bool github)
    {
        string prefix = $"ArcticC.Starter/{template.ToString().ToLowerInvariant()}/";
        var files = new List<TemplateFile>
        {
            new("ArcticC.Starter/LICENSE", "LICENSE"),
            new(prefix + ProjectManifest.ManifestFileName, ProjectManifest.ManifestFileName),
            new(prefix + MainFileName, MainFileName),
            new(prefix + "README.md", "README.md"),
        };
        if (template == ProjectTemplate.Modular)
        {
            files.Add(new(prefix + "distance.arcticc", Path.Combine("src", "distance.arcticc")));
            files.Add(new(prefix + "report.arcticc", Path.Combine("src", "report.arcticc")));
            files.Add(new(prefix + "trip.test.arcticc", Path.Combine("tests", "trip.test.arcticc")));
        }
        else
        {
            files.Add(new(prefix + "logic.arcticc", "logic.arcticc"));
            files.Add(new(prefix + "logic.test.arcticc", Path.Combine("tests", "logic.test.arcticc")));
        }
        if (github)
            files.Add(new TemplateFile("ArcticC.Starter/workflow", Path.Combine(".github", "workflows", "arcticc.yml")));
        if (template == ProjectTemplate.Desktop)
            files.Add(new TemplateFile(prefix + LayoutFileName, LayoutFileName));
        return files.ToArray();
    }

    internal static Dictionary<string, byte[]> ReadGitHubStarter(ProjectTemplate template)
    {
        var result = new Dictionary<string, byte[]>();
        foreach (TemplateFile file in StarterFiles(template, github: true))
        {
            using Stream source = OpenResource(file);
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            result.Add(file.RelativePath.Replace('\\', '/'), buffer.ToArray());
        }
        return result;
    }

    private static Stream OpenResource(TemplateFile file) =>
        typeof(ProjectWorkspace).Assembly.GetManifestResourceStream(file.ResourceName)
        ?? throw new IOException($"Manjka datoteka predloge {file.RelativePath}.");

    private static void WriteTemplate(string directory, TemplateFile[] files, params string[] required)
    {
        foreach (string path in required)
            if (!files.Any(file => file.RelativePath == path))
                throw new IOException($"Manjka datoteka predloge {path}.");

        foreach (TemplateFile file in files)
        {
            using Stream source = OpenResource(file);
            string path = Path.Combine(directory, file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(destination);
        }
    }

    private static string SystemTemplateDestination(string file)
    {
        if (file == ProjectManifest.ManifestFileName || file is "LICENSE" or "LICENSING.md")
            return file;
        if (file.StartsWith("apps/", StringComparison.Ordinal))
            return Path.Combine(VisualDirectoryName, file.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));

        foreach (string directory in SystemTemplateAssetDirectories)
            if (file.StartsWith(directory + ".", StringComparison.Ordinal))
                return Path.Combine(VisualDirectoryName, directory, file[(directory.Length + 1)..]);

        string folder = file.EndsWith(SourceExtension, StringComparison.OrdinalIgnoreCase) ? SourceDirectoryName : VisualDirectoryName;
        return Path.Combine(folder, file);
    }

    private static IEnumerable<string> ParentDirectories(string file)
    {
        while (Path.GetDirectoryName(file) is { Length: > 0 } directory)
        {
            yield return directory;
            file = directory;
        }
    }

    private static void RemoveStagingDirectory(string path, TemplateFile[]? templateFiles)
    {
        IEnumerable<string> files = templateFiles?.Select(file => file.RelativePath)
            ?? [ProjectManifest.ManifestFileName, MainFileName, LayoutFileName];
        foreach (string file in files)
            TryRemove(() => File.Delete(Path.Combine(path, file)));
        foreach (string directory in files.SelectMany(ParentDirectories).Distinct(StringComparer.Ordinal)
                     .OrderByDescending(name => name.Length))
            TryRemove(() => Directory.Delete(Path.Combine(path, directory)));
        TryRemove(() => Directory.Delete(path));
    }

    private static void TryRemove(Action remove)
    {
        try { remove(); }
        catch (Exception exception) when (IsFileOperationError(exception)) { }
    }

    private static bool IsFileOperationError(Exception exception) => exception is IOException or
        UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;
}
