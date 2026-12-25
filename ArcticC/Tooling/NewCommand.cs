using ArcticC.Projects;

namespace ArcticC.Tooling;

internal static class NewCommand
{
    private const string Usage = "Usage: arcticc new <modular|game|desktop|microcontroller> <directory> [--github] or arcticc new --list";

    internal static ProjectTemplate? Starter(string name) => name.ToLowerInvariant() switch
    {
        "modular" => ProjectTemplate.Modular,
        "game" => ProjectTemplate.Game,
        "desktop" => ProjectTemplate.Desktop,
        "microcontroller" => ProjectTemplate.Microcontroller,
        _ => null
    };

    internal static int Run(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
    {
        if (args is ["--list" or "--help" or "-h"])
        {
            output.WriteLine(Usage);
            output.WriteLine("  --github         Include a GitHub Actions workflow for strict checks and tests.");
            output.WriteLine("Choose a new directory inside an existing folder.");
            output.WriteLine("  modular          Build a trip report with separate source modules and tests.");
            output.WriteLine("  game             Play a terminal puzzle on a grid of ice.");
            output.WriteLine("  desktop          Convert temperatures in the visual project host.");
            output.WriteLine("  microcontroller  Simulate LED pulses and generate an Arduino sketch.");
            return 0;
        }

        bool github = args is [_, _, "--github"];
        if (github)
            args = args[..2];
        if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]) || args[1].StartsWith('-'))
            return Fail(error, Usage);

        ProjectTemplate? template = Starter(args[0]);
        if (template is null)
            return Fail(error, Usage);

        try
        {
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1]));
            string? parent = Path.GetDirectoryName(path);
            if (parent is null || !Directory.Exists(parent))
                return Fail(error, "Choose a new directory inside an existing folder.");
            if (Directory.Exists(path) || File.Exists(path))
                return Fail(error, $"Destination already exists: {path}");

            ProjectWorkspace project = ProjectWorkspace.Create(parent, Path.GetFileName(path), template.Value, github);
            output.WriteLine($"Created {args[0]} project at {project.RootPath}");
            output.WriteLine("From the project directory, run:");
            output.WriteLine("  arcticc test");
            output.WriteLine(template == ProjectTemplate.Desktop ? "  arcticc serve ." : "  arcticc run main.arcticc");
            if (template == ProjectTemplate.Modular)
                output.WriteLine("  arcticc graph .");
            return 0;
        }
        catch (Exception exception) when (exception is ProjectManifestException or IOException or
            UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail(error, exception.Message);
        }
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine($"arcticc: {message}");
        return 2;
    }
}
