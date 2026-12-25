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
            [--mit-holder <name>]          Also create a new MIT LICENSE for this holder
          publish                          Publish an immutable version to a directory
          search [term] [--json]           Find published package versions, optionally as JSON
          info <name>[@<version>]          Inspect files, dependencies and SHA-256 without installing
          submit                           Prepare a community release for review (see 'pkg submit --help')
          add <name>[@<version>]           Install a package and record its exact version
          outdated [name] [--json]         Compare direct pins with available releases
          upgrade [name[@<version>]]       Upgrade one or all direct dependencies
            [--patch | --minor | --latest] Choose a release policy instead of an exact version
            [--dry-run]                    Check the new graph without writing any files
          restore [--locked]               Verify and install the full dependency graph
          install [<name>[@<version>]]     Alias for add, or restore without an argument
          list                             Show direct and transitive dependencies
          remove <name>                    Remove a direct dependency and prune its lock
        Set ARCTICC_REGISTRY or use ~/.arcticc/registry. Without either, reads use the bundled libraries.
        Use --bundled for offline access to series and telemetry, including outdated and upgrade.
        Use --community to read the public library catalog. Add --registry to select a community mirror.
        Use --sha256 <digest> with an exact name@version on add, install or upgrade to require specific bytes.
        Upgrade stays within the current major, or the current minor for 0.x. Use --latest across majors.
        """;

    private const string InstallUsage = """
        Usage: arcticc install [<name>[@<version>]] [--project <directory>] [--registry <directory|https-url> | --bundled]
               arcticc install --locked [--project <directory>] [--registry <directory|https-url> | --bundled]
        With a name, pin a package. Without a name, restore the project's dependencies.
        Use --community for reviewed libraries, optionally with --registry to select a community mirror.
        With an exact name@version use --sha256 <digest> to verify the selected archive.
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
        bool submit = args[0] == "submit";
        string usage = install ? InstallUsage : submit ? PackageSubmission.Usage : Usage;
        if (args.Count == 2 && args[1] is "--help" or "-h")
        {
            output.WriteLine(usage);
            return 0;
        }

        try
        {
            string action = args[0];
            string? argument = null, project = null, location = null, version = null, holder = null;
            string? digest = null, repository = null, revision = null, summary = null, summarySl = null, destination = null;
            bool locked = false, bundled = false, community = false, dryRun = false, json = false;
            string? policy = null;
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
                    case "--community" when !community: community = true; break;
                    case "--sha256" when digest == null: digest = Value(); break;
                    case "--repository" when submit && repository == null: repository = Value(); break;
                    case "--revision" when submit && revision == null: revision = Value(); break;
                    case "--summary" when submit && summary == null: summary = Value(); break;
                    case "--summary-sl" when submit && summarySl == null: summarySl = Value(); break;
                    case "--output" when submit && destination == null: destination = Value(); break;
                    case "--dry-run" when (submit || action == "upgrade") && !dryRun: dryRun = true; break;
                    case "--json" when action is ("outdated" or "search") && !json: json = true; break;
                    case "--patch" or "--minor" or "--latest" when action == "upgrade" && policy == null:
                        policy = option;
                        break;
                    case "--version" when action == "init" && version == null: version = Value(); break;
                    case "--mit-holder" when action == "init" && holder == null: holder = Value(); break;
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
            if ((locked && action != "restore") || (bundled && community) ||
                ((bundled || community) && action is not ("add" or "restore" or "search" or "info" or "outdated" or "upgrade")) ||
                (digest != null && (action is not ("add" or "upgrade") || argument?.Contains('@') != true)) ||
                (policy != null && argument?.Contains('@') == true) || action switch
                {
                    "add" or "remove" or "init" or "info" => argument == null,
                    "submit" => argument != null || repository == null || revision == null || summary == null ||
                        (dryRun == (destination != null)),
                    "publish" or "list" or "restore" => argument != null,
                    "search" or "outdated" or "upgrade" => false,
                    _ => true
                })
                throw new ArgumentException(usage);

            var registry = new PackageRegistry(location, bundled, community || submit);
            PackageId Requested() => argument!.Contains('@') ? PackageId.Parse(argument) : registry.Latest(argument);
            if (action == "search")
            {
                var hits = registry.Search(argument ?? "");
                if (json)
                    output.WriteLine(JsonSerializer.Serialize(hits.Select(id => new
                    {
                        id.Name,
                        id.Version,
                        sha256 = registry.Digest(id),
                        metadata = community ? registry.Catalog[id.ToString()] : null
                    }), Json));
                else
                    foreach (var id in hits)
                        output.WriteLine(community ? $"{id}  {registry.Catalog[id.ToString()].Summary}" : id.ToString());
                return 0;
            }
            if (action == "info")
            {
                registry.Describe(Requested(), output);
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
                var created = new List<(string Path, byte[] Bytes)>();
                void Create(string path, byte[] bytes)
                {
                    Save(path, bytes);
                    created.Add((path, bytes));
                }
                try
                {
                    if (holder != null)
                    {
                        string license = Resolve(root, "LICENSE");
                        if (Path.Exists(license))
                            throw new InvalidDataException("An existing LICENSE cannot be replaced. Omit --mit-holder.");
                        Create(license, PackageSubmission.NewNotice(holder));
                    }
                    if (!File.Exists(source))
                        Create(source, Utf8.GetBytes("export func add(a, b) {\n    return a + b;\n}\n"));
                    Save(manifestPath, initialized, original);
                }
                catch
                {
                    foreach (var (path, bytes) in created)
                        if (File.Exists(path) && Read(path).AsSpan().SequenceEqual(bytes))
                            File.Delete(path);
                    throw;
                }
                output.WriteLine($"Initialized {id} in {root}");
                return 0;
            }

            if (action == "publish" || submit)
            {
                if (data["package"] is not JsonObject metadata || metadata["name"] == null)
                    throw new InvalidDataException("Missing package metadata. Run 'arcticc pkg init <name>' first.");
                PackageId id = PackageId.Parse(metadata["name"]!.GetValue<string>(), metadata["version"]?.GetValue<string>());
                if (submit)
                {
                    PackageSubmission.Prepare(id, manifest, data, registry, repository!, revision!, summary!,
                        summarySl ?? "", destination, output);
                    return 0;
                }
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
            if (action is "outdated" or "upgrade")
            {
                PackageId? exact = action == "upgrade" && argument?.Contains('@') == true
                    ? PackageId.Parse(argument) : null;
                var rows = PackageUpdates.Available(manifest.Packages, registry, exact?.Name ?? argument);
                if (action == "outdated")
                {
                    PackageUpdates.Report(rows, json, output);
                    return 0;
                }

                // Require a coherent baseline before changing any pins. A missing
                // lock or a replaced archive must not vanish behind an upgrade.
                bool changed = PackageUpdates.Select(data, rows, policy, exact, registry, digest);
                PackageLock.Restore(root, manifest.Packages, registry, previous, locked: true, remove: false, dryRun: true);
                if (!changed)
                {
                    output.WriteLine("No upgrades under the selected policy. No files written.");
                    return 0;
                }
                updated = Encode(data);
                manifest = ProjectManifest.Parse(updated, manifestPath);
            }
            if (action is "add" or "remove")
            {
                data["packages"] ??= new JsonObject();
                JsonObject packages = data["packages"]!.AsObject();
                if (action == "add")
                {
                    PackageId id = Requested();
                    if (digest != null)
                        registry.Require(id, digest);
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

            byte[] next = PackageLock.Restore(root, manifest.Packages, registry, previous, locked, action == "remove", dryRun);
            if (dryRun)
            {
                PackageUpdates.Describe(PackageLock.Load(previous!), PackageLock.Load(next), true, output);
                return 0;
            }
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

            if (action == "upgrade")
                PackageUpdates.Describe(PackageLock.Load(previous!), PackageLock.Load(next), false, output);
            else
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
