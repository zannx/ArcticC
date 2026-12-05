using ArcticC.Compiler;

namespace ArcticC.Projects;

internal enum BootImageFormat
{
    Multiboot,
    Elf,
}

internal static class FreestandingProjectImage
{
    internal static string DefaultOutputPath(string projectPath, BootImageFormat format = BootImageFormat.Multiboot,
        bool hardwarePreview = false) => DefaultOutputPath(OpenProject(projectPath), format, hardwarePreview);

    internal static string Build(string projectPath, string? outputPath = null, string? gccPath = null,
        CancellationToken cancellationToken = default, bool overwriteExistingFile = false, bool? slovenianKeyboard = null,
        BootImageFormat format = BootImageFormat.Multiboot, bool hardwarePreview = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProjectWorkspace project = OpenProject(projectPath);
        string destination = Path.GetFullPath(outputPath ?? DefaultOutputPath(project, format, hardwarePreview));
        return BuildFiles(project.RootPath, destination, gccPath, cancellationToken, overwriteExistingFile,
            slovenianKeyboard, requireLayout: false, acknowledgePreviewInput: false, format, enablePackageInstall: false,
            hardwarePreview: hardwarePreview);
    }

    internal static string BuildPreview(string root, string outputPath, CancellationToken cancellationToken,
        bool acknowledgePreviewInput) =>
        BuildFiles(root, outputPath, gccPath: null, cancellationToken, overwriteExistingFile: false,
            slovenianKeyboard: !acknowledgePreviewInput, requireLayout: true, acknowledgePreviewInput,
            BootImageFormat.Multiboot, enablePackageInstall: false);

    internal static string BuildInstallPreview(string root, string outputPath, CancellationToken cancellationToken,
        bool acknowledgePreviewInput) =>
        BuildFiles(root, outputPath, gccPath: null, cancellationToken, overwriteExistingFile: false,
            slovenianKeyboard: !acknowledgePreviewInput, requireLayout: true, acknowledgePreviewInput,
            BootImageFormat.Multiboot, enablePackageInstall: true);

    private static ProjectWorkspace OpenProject(string projectPath)
    {
        ProjectWorkspace project = ProjectWorkspace.Open(projectPath);
        if (!project.IsFreestanding)
            throw new ProjectManifestException("The image command requires a freestanding project.", project.ManifestPath);
        return project;
    }

    private static string DefaultOutputPath(ProjectWorkspace project, BootImageFormat format, bool hardwarePreview)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project.RootPath));
        if (name.Length == 0)
            name = "arcticc-system";
        if (hardwarePreview)
            name += "-hardware-preview";
        string extension = format == BootImageFormat.Elf ? ".elf" : ".bin";
        return Path.Combine(project.RootPath, name + extension);
    }

    private static string BuildFiles(string root, string outputPath, string? gccPath, CancellationToken cancellationToken,
        bool overwriteExistingFile, bool? slovenianKeyboard, bool requireLayout, bool acknowledgePreviewInput, BootImageFormat format,
        bool enablePackageInstall, bool hardwarePreview = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string manifestPath = Path.GetFullPath(Path.Combine(root, ProjectManifest.ManifestFileName));
        ProjectManifest manifest = ProjectManifest.Load(manifestPath);
        if (!manifest.IsFreestanding)
            throw new ProjectManifestException("The image command requires a freestanding project.", manifestPath);
        root = manifest.DirectoryPath;
        string source = GetSourcePath(root);
        string? layout = ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.LayoutFileName);
        string? boot = ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.BootLayoutFileName);
        string? desktop = ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.DesktopLayoutFileName);
        if (layout is null && (requireLayout || boot is not null || desktop is not null || slovenianKeyboard == true))
            throw new NativeCompilationException($"The visual image requires '{ProjectWorkspace.LayoutFileName}' or " +
                $"'{ProjectWorkspace.VisualDirectoryName}/{ProjectWorkspace.LayoutFileName}'.");

        if (overwriteExistingFile)
        {
            StringComparison pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string?[] projectInputs =
            [
                manifestPath, source, layout, boot, desktop,
                ProjectWorkspace.FindVisualFile(root, ProjectWorkspace.BootArtworkFileName),
                boot is null ? null : Path.Combine(Path.GetDirectoryName(boot)!, ProjectWorkspace.BootArtworkFileName),
            ];
            bool IsOutput(string? path) => string.Equals(path, outputPath, pathComparison);
            IEnumerable<string> desktopLayouts = desktop is null ? [] : FreestandingVisualLayout.GetApplicationLayoutPaths(desktop);
            string[] applicationLayouts = manifest.Applications.Values.Select(ProcessWindowLayout.SidecarPath).Where(File.Exists)
                .Concat(desktopLayouts).ToArray();
            if (projectInputs.Concat(manifest.Applications.Values).Any(IsOutput) ||
                applicationLayouts.Any(IsOutput) || applicationLayouts.SelectMany(FreestandingVisualLayout.GetWidgetImagePaths).Any(IsOutput) ||
                desktop is not null && FreestandingVisualLayout.GetDesktopWallpaperImagePaths(desktop).Any(IsOutput))
                throw new NativeCompilationException("The output must be different from the project sources, layouts and images.");
        }

        return NativeCompiler.Compile(source, outputPath, gccPath, CompilationTarget.Freestanding,
            cancellationToken: cancellationToken, overwriteExistingFile: overwriteExistingFile,
            layoutPath: layout, bootLayoutPath: boot, desktopLayoutPath: desktop,
            acknowledgePreviewInput: acknowledgePreviewInput,
            slovenianKeyboard: layout is not null && (slovenianKeyboard ?? true),
            elfBootImage: format == BootImageFormat.Elf,
            processApplications: manifest.Applications,
            enablePackageInstall: enablePackageInstall && manifest.StorageImagePath is not null,
            hardwarePreview: hardwarePreview);
    }

    internal static string GetSourcePath(string root) => ProjectWorkspace.FindSourcePath(root) ??
        throw new NativeCompilationException($"The project requires '{ProjectWorkspace.MainFileName}' or " +
            $"'{ProjectWorkspace.SourceDirectoryName}/{ProjectWorkspace.MainFileName}'.");
}
