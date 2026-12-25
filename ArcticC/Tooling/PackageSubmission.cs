using ArcticC.Projects;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

// Produces the same review tree as community/registry.py prepare. Never post
// source, run submitted code, or write directly into the published catalog.
internal static class PackageSubmission
{
    internal const string Usage = """
        Usage: arcticc pkg submit [--project <library>] --repository https://github.com/owner/repository
            --revision <full-commit-sha> --summary <description> [--summary-sl <description>]
            (--dry-run | --output <fork>/community/registry) [--registry <community mirror>]
        Reads the public catalog and published dependencies. No upload or Git operations.
        Provide your MIT LICENSE, arcticc.json and reachable .arcticc modules under src/.
        Review the generated files before opening a pull request.
        """;

    internal static void Prepare(PackageId id, ProjectManifest project, JsonObject manifest,
        PackageRegistry registry, string repository, string revision, string summary, string summarySl,
        string? destination, TextWriter output)
    {
        if (id.Name is "series" or "telemetry" or "sensor-units" ||
            repository.Equals(PackageCatalogEntry.ProjectUrl, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use your own repository and a non-reserved library name.");
        PackageCatalogEntry.Owner(repository);
        PackageCatalogEntry.ValidateRevision(revision);
        PackageCatalogEntry.ValidateText(summary);
        PackageCatalogEntry.ValidateText(summarySl, optional: true);
        if (manifest.Any(p => p.Key is not ("package" or "packages")) ||
            manifest["package"]!.AsObject().Count != 2)
            throw new InvalidDataException("Use only package (name and version) and optional packages in arcticc.json.");

        string root = project.DirectoryPath;
        string notice = Notice(root);
        var archive = PackageArchive.Build(id, project);
        ValidateTree(root, archive.Files);
        var files = new Dictionary<string, byte[]>
        {
            ["arcticc.json"] = Encode(manifest),
            ["LICENSE"] = Utf8.GetBytes(notice + "\n")
        };
        string header = $"°\n{notice}\n°\n";
        foreach (var (path, text) in archive.Files)
        {
            string source = text.Replace("\r\n", "\n").Replace('\r', '\n');
            files["src/" + path] = Utf8.GetBytes(source);
            archive.Files[path] = source.StartsWith(header, StringComparison.Ordinal) ? source : header + source;
        }
        byte[] bytes = Encode(archive);
        string sha256 = PackageRegistry.Hash(bytes);
        files.Add("metadata.json", Encode(new { repository, revision, summary, summary_sl = summarySl, license = "MIT", sha256 }));

        if (registry.Catalog.ContainsKey(id.ToString()))
            throw new InvalidDataException($"{id} already exists. Increment the version.");
        if (registry.Catalog.Values.Any(entry => entry.Name == id.Name &&
            !entry.Repository.Equals(repository, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"A different repository maintains {id.Name}.");
        ValidateConsumer(PackageArchive.Open(id, bytes), registry);

        output.WriteLine($"{id} (MIT) from {repository}/tree/{revision}");
        output.WriteLine(summary);
        if (summarySl != "")
            output.WriteLine(summarySl);
        output.WriteLine($"Distributed archive SHA-256: {sha256}");
        foreach (var (name, version) in archive.Packages)
            output.WriteLine($"Dependency: {name}@{version}");
        foreach (var (path, data) in files)
            output.WriteLine($"  {path} ({data.Length} bytes)");
        if (destination == null)
            output.WriteLine("Dry run complete. Nothing submitted.");
        else
        {
            string directory = Path.GetFullPath(destination);
            if (ProjectEntries.ContainsPath(Path.Combine(root, "src"), directory, isFolder: true))
                throw new InvalidDataException("Place the review directory outside the library's src/.");
            string release = Stage(directory, id, repository, files);
            output.WriteLine($"Ready for review at {release}");
            output.WriteLine("Check the files and open a pull request for this folder. Nothing uploaded.");
        }
    }

    private static string Terms()
    {
        using var resource = typeof(PackageSubmission).Assembly.GetManifestResourceStream("ArcticC.Starter/LICENSE")
            ?? throw new InvalidDataException("Missing MIT license template.");
        using var reader = new StreamReader(resource, Utf8);
        string template = reader.ReadToEnd().Replace("\r\n", "\n").Trim();
        return template.Split("\n\n", 3)[2];
    }

    internal static byte[] NewNotice(string holder)
    {
        PackageCatalogEntry.ValidateText(holder, field: "copyright holder");
        if (holder.Contains('°'))
            throw new InvalidDataException("The copyright holder cannot include a comment delimiter.");
        return Utf8.GetBytes($"MIT License\n\nCopyright (c) {DateTime.UtcNow.Year} {holder}\n\n{Terms()}\n");
    }

    private static string Notice(string root)
    {
        byte[] bytes = Read(Resolve(root, "LICENSE"));
        string notice = Text(bytes).Replace("\r\n", "\n").Trim();
        if (bytes.Length > 65536 || !Regex.IsMatch(notice, @"\AMIT License\n\nCopyright \(c\) [0-9]{4} [^\r\n°]+\n\n") ||
            !notice.Split("\n\n", 3)[2].Equals(Terms(), StringComparison.Ordinal))
            throw new InvalidDataException("Use community/LICENSE (MIT) with your copyright year and holder.");
        return notice;
    }

    private static void ValidateTree(string root, Dictionary<string, string> expected)
    {
        var remaining = new HashSet<string>(expected.Keys, StringComparer.Ordinal);
        Visit(Resolve(root, "src"), "", 1);
        if (remaining.Count != 0)
            throw new InvalidDataException("Use exact source path casing and forward slashes.");

        void Visit(string directory, string prefix, int depth)
        {
            if (depth > 64)
                throw new InvalidDataException("Source tree exceeds 64 levels.");
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                string part = Path.GetFileName(entry);
                string path = prefix + part;
                string file = Resolve(directory, part);
                if (Directory.Exists(file) && expected.Keys.Any(key => key.StartsWith(path + "/", StringComparison.Ordinal)))
                    Visit(file, path + "/", depth + 1);
                else if (!remaining.Remove(path))
                    throw new InvalidDataException($"Unexpected or unreachable entry under src/: {path}");
            }
        }
    }

    // Import the exact distribution, including embedded notices, as a fresh application would.
    private static void ValidateConsumer(PackageArchive archive, PackageRegistry registry)
    {
        var stage = Directory.CreateTempSubdirectory("arcticc-review-");
        try
        {
            string root = stage.FullName;
            PackageLock.Restore(root, archive.Packages, registry, null, locked: false, remove: false);
            foreach (var (path, bytes) in archive.Installation())
                Save(Resolve(root, $"{PackageId.Cache}/{archive.Name}/{archive.Version}/{path}"), bytes);
            var packages = new Dictionary<string, string> { [archive.Name] = archive.Version };
            Save(Resolve(root, ProjectManifest.ManifestFileName), Encode(new { packages }));
            string consumer = $"import \"dep:{archive.Name}\" as lib;\n";
            if (SourceCheck.FindError(consumer, Path.Combine(root, "check.arcticc"), strict: true) is { } error)
                throw new InvalidDataException($"Imported library failed strict checking: {error.Message}");
        }
        finally { stage.Delete(recursive: true); }
    }

    private static string Stage(string output, PackageId id, string repository, Dictionary<string, byte[]> files)
    {
        if (Directory.Exists(output) && (File.GetAttributes(output) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Select an ordinary review directory.");
        string target = Resolve(output, $"{id.Name}/{id.Version}");
        if (Path.Exists(target))
            throw new InvalidDataException($"{id} already exists in the review directory.");
        string parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        // The fork can contain releases that have not yet reached the public site.
        foreach (string sibling in Directory.EnumerateDirectories(parent))
        {
            string version = PackageId.Parse(id.Name, Path.GetFileName(sibling)).Version;
            string metadata = Resolve(parent, $"{version}/metadata.json");
            string? existing = Decode<JsonObject>(Read(metadata))["repository"]?.GetValue<string>();
            if (!repository.Equals(existing, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"A different repository maintains {id.Name} in the review directory.");
        }
        string pending = Path.Combine(parent, $".arcticc-review-{Guid.NewGuid():N}");
        Directory.CreateDirectory(pending);
        try
        {
            foreach (var (path, bytes) in files)
                Save(Resolve(pending, path), bytes);
            Directory.Move(pending, target);
        }
        catch
        {
            Directory.Delete(pending, recursive: true);
            throw;
        }
        return target;
    }
}
