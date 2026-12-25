using ArcticC.Projects;
using ArcticC.Syntax;
using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

internal static class PackageCommand
{
    internal const string Usage = """
        Usage: arcticc pkg <command> [--project <directory>] [--registry <directory|https-url> | --bundled]
          init <name> [--version <x.y.z>]  Create package metadata and src/lib.arcticc
          publish                          Publish an immutable version to a directory
          search [term]                    Find published package versions
          add <name>[@<version>]           Install a package and record its exact version
          restore [--locked]               Verify and install the full dependency graph
          install [<name>[@<version>]]     Alias for add, or restore without an argument
          list                             Show direct and transitive dependencies
          remove <name>                    Remove a direct dependency and prune its lock
        Set ARCTICC_REGISTRY or use ~/.arcticc/registry. Without either, reads use the bundled libraries.
        Use --bundled with search, add, install or restore for offline access to series and telemetry.
        """;

    private const string InstallUsage = """
        Usage: arcticc install [<name>[@<version>]] [--project <directory>] [--registry <directory|https-url> | --bundled]
               arcticc install --locked [--project <directory>] [--registry <directory|https-url> | --bundled]
        With a name, pin a package. Without a name, restore the project's dependencies.
        Use --locked to require an unchanged lock file. Try 'arcticc install telemetry --bundled' offline.
        """;

    internal static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        if (args.Count == 0 || (args.Count == 1 && args[0] is "help" or "--help" or "-h"))
        {
            output.WriteLine(Usage);
            return 0;
        }

        bool install = args[0] == "install";
        string usage = install ? InstallUsage : Usage;
        if (install && args.Count == 2 && args[1] is "--help" or "-h")
        {
            output.WriteLine(usage);
            return 0;
        }

        try
        {
            string action = args[0];
            string? argument = null, project = null, location = null, version = null;
            bool locked = false, bundled = false;
            for (int i = 1; i < args.Count; i++)
            {
                string option = args[i];
                string Value()
                {
                    if (++i >= args.Count || args[i].StartsWith('-') || string.IsNullOrWhiteSpace(args[i]))
                        throw new ArgumentException($"Missing value for {option}.");
                    return args[i];
                }

                switch (option)
                {
                    case "--project" when project == null: project = Value(); break;
                    case "--registry" when location == null && !bundled: location = Value(); break;
                    case "--bundled" when !bundled && location == null: bundled = true; break;
                    case "--version" when action == "init" && version == null: version = Value(); break;
                    case "--locked" when !locked: locked = true; break;
                    default:
                        if (argument != null || option.StartsWith('-') || string.IsNullOrWhiteSpace(option))
                            throw new ArgumentException(usage);
                        argument = option;
                        break;
                }
            }

            if (action == "install")
                action = argument == null ? "restore" : "add";
            if ((locked && action != "restore") || (bundled && action is not ("add" or "restore" or "search")) || action switch
                {
                    "add" or "remove" or "init" => argument == null,
                    "publish" or "list" or "restore" => argument != null,
                    "search" => false,
                    _ => true
                })
                throw new ArgumentException(usage);

            var registry = new PackageRegistry(location, bundled);
            if (action == "search")
            {
                foreach (var id in registry.Search(argument ?? ""))
                    output.WriteLine(id);
                return 0;
            }

            string root = Path.GetFullPath(project ?? ".");
            if (project == null && action != "init" && ProjectManifest.FindNearest(root) is { } nearest)
                root = Path.GetDirectoryName(nearest)!;
            string manifestPath = Resolve(root, ProjectManifest.ManifestFileName);
            byte[]? original = Existing(manifestPath);
            if (original == null && action is not ("init" or "add"))
                throw new InvalidDataException($"No project manifest at '{manifestPath}'.");
            string text = original == null ? "{}" : Text(original);
            var manifest = ProjectManifest.Parse(text, manifestPath);
            JsonObject data = JsonNode.Parse(text, documentOptions: new() { AllowDuplicateProperties = false })!.AsObject();

            if (action == "init")
            {
                PackageId id = PackageId.Parse(argument!, version ?? "0.1.0");
                if (data.ContainsKey("package"))
                    throw new InvalidDataException($"Package metadata already exists in '{manifestPath}'.");
                data["package"] = new JsonObject { ["name"] = id.Name, ["version"] = id.Version };
                byte[] initialized = Encode(data);
                string source = Resolve(root, "src/" + PackageId.Entry);
                if (!File.Exists(source))
                    Save(source, Utf8.GetBytes("export func add(a, b) {\n    return a + b;\n}\n"));
                Save(manifestPath, initialized, original);
                output.WriteLine($"Initialized {id} in {root}");
                return 0;
            }

            if (action == "publish")
            {
                if (data["package"] is not JsonObject metadata || metadata["name"] == null)
                    throw new InvalidDataException("Missing package metadata. Run 'arcticc pkg init <name>' first.");
                PackageId id = PackageId.Parse(metadata["name"]!.GetValue<string>(), metadata["version"]?.GetValue<string>());
                byte[] archive = Encode(PackageArchive.Build(id, manifest));
                registry.Publish(id, archive);
                output.WriteLine($"Published {id} (SHA-256 {PackageRegistry.Hash(archive)})");
                return 0;
            }

            string lockPath = Resolve(root, PackageLock.FileName);
            byte[]? previous = Existing(lockPath);
            if (action == "list")
            {
                foreach (var (name, value) in manifest.Packages.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    output.WriteLine($"{name}@{value} (direct)");
                if (previous != null)
                {
                    foreach (string key in PackageLock.Load(previous).Packages.Keys.Order(StringComparer.Ordinal))
                    {
                        PackageId id = PackageId.Parse(key);
                        if (manifest.Packages.GetValueOrDefault(id.Name) != id.Version)
                            output.WriteLine($"{key} (transitive)");
                    }
                }
                return 0;
            }

            byte[]? updated = null;
            string? change = null;
            if (action is "add" or "remove")
            {
                data["packages"] ??= new JsonObject();
                JsonObject packages = data["packages"]!.AsObject();
                if (action == "add")
                {
                    PackageId id = argument!.Contains('@') ? PackageId.Parse(argument) : registry.Latest(argument);
                    if (manifest.Dependencies.ContainsKey(id.Name) && !manifest.Packages.ContainsKey(id.Name))
                        throw new InvalidDataException($"'{id.Name}' already names a local dependency.");
                    packages[id.Name] = id.Version;
                    change = $"Added {id}. Import with 'import \"dep:{id.Name}\" as lib;'.";
                }
                else
                {
                    PackageId.ValidateName(argument!);
                    if (!packages.Remove(argument!))
                        throw new InvalidDataException($"'{argument}' is not a direct package dependency.");
                    change = $"Removed {argument}.";
                }
                updated = Encode(data);
                manifest = ProjectManifest.Parse(updated, manifestPath);
            }

            byte[] next = PackageLock.Restore(root, manifest.Packages, registry, previous, locked, action == "remove");
            bool saveLock = !ReferenceEquals(next, previous);
            if (saveLock)
                Save(lockPath, next, previous);
            try
            {
                if (updated != null)
                    Save(manifestPath, updated, original);
            }
            catch
            {
                if (saveLock && Read(lockPath).AsSpan().SequenceEqual(next))
                {
                    if (previous == null)
                        File.Delete(lockPath);
                    else
                        Save(lockPath, previous, next);
                }
                throw;
            }

            output.WriteLine(change ?? $"Restored {PackageLock.Load(next).Packages.Count} package(s).");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or InvalidOperationException or SecurityException
            or JsonException or ProjectManifestException or LanguageException or HttpRequestException or OperationCanceledException)
        {
            error.WriteLine($"arcticc {(install ? "install" : "pkg")}: error: {exception.Message}");
            return 2;
        }
    }
}
