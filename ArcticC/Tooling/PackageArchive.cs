using ArcticC.Projects;
using ArcticC.Syntax;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

// Each archive contains only the reachable source modules and exact package
// references. The installer generates the dependency manifest itself.
internal sealed record PackageArchive(string Name, string Version,
    Dictionary<string, string> Packages, Dictionary<string, string> Files)
{
    internal static PackageArchive Build(PackageId id, ProjectManifest project)
    {
        int size = 0;
        var archive = new PackageArchive(id.Name, id.Version,
            new(project.Packages.OrderBy(pair => pair.Key, StringComparer.Ordinal)), new());
        archive.WalkSources(file =>
        {
            byte[] bytes = Read(Resolve(project.DirectoryPath, "src/" + file));
            if ((size += bytes.Length) > MaxBytes)
                throw new InvalidDataException("Package sources exceed 4 MiB.");
            return archive.Files[file] = Text(bytes);
        });
        return archive;
    }

    internal static PackageArchive Open(PackageId requested, byte[] bytes)
    {
        var archive = Decode<PackageArchive>(bytes);
        if (archive.Name != requested.Name || archive.Version != requested.Version)
            throw new InvalidDataException($"Registry returned the wrong package for '{requested}'.");
        foreach (var (name, version) in archive.Packages)
            _ = PackageId.Parse(name, version);

        archive.WalkSources(file =>
            archive.Files.TryGetValue(file, out string? text) && text != null
                ? text
                : throw new InvalidDataException($"Missing source '{file}' in {requested}."));
        return archive;
    }

    private void WalkSources(Func<string, string> load)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visit(PackageId.Entry);
        if (visited.Count != Files.Count)
            throw new InvalidDataException($"Unexpected source paths in {Name}@{Version}.");

        void Visit(string file)
        {
            if (active.Contains(file))
                throw new InvalidDataException($"Cyclic source import '{file}' in {Name}@{Version}.");
            if (!visited.Add(file))
                return;
            if (visited.Count > 256 || active.Count >= 64)
                throw new InvalidDataException("Package exceeds the limit of 256 sources or 64 nested imports.");
            if (!paths.Add(file))
                throw new InvalidDataException($"Conflicting source paths near '{file}'.");

            active.Add(file);
            var program = Parser.Parse(Lexer.Tokenize(load(file), file));
            foreach (var import in program.OfType<ImportStatement>())
            {
                if (import.Path.StartsWith("std:", StringComparison.Ordinal))
                    continue;
                if (import.Path.StartsWith("dep:", StringComparison.Ordinal))
                {
                    if (!Packages.ContainsKey(import.Path[4..]))
                        throw new InvalidDataException($"'{file}' imports '{import.Path}'. Declare it in 'packages' or import a relative file under src/.");
                    continue;
                }
                Visit(RelativeSource(file, import.Path));
            }
            active.Remove(file);
        }
    }

    private static string RelativeSource(string importer, string requested)
    {
        if (!requested.EndsWith(".arcticc", StringComparison.Ordinal))
            throw new InvalidDataException($"Invalid package source '{requested}'.");
        var parts = importer.Split('/').SkipLast(1).ToList();
        foreach (string part in requested.Split('/'))
        {
            if (part == ".")
                continue;
            if (part == ".." && parts.Count > 0)
                parts.RemoveAt(parts.Count - 1);
            else if (ProjectEntries.IsValidName(part) && !part.StartsWith('.') &&
                part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                parts.Add(part);
            else
                throw new InvalidDataException($"Invalid relative source '{requested}'. Use '/' and stay inside src/.");
        }

        string path = string.Join('/', parts);
        if (path.Length > 240 || parts.SkipLast(1).Any(part =>
            part.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase) ||
            part.Equals(ProjectManifest.ManifestFileName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Invalid package source '{path}'.");
        return path;
    }

    internal IEnumerable<(string File, byte[] Bytes)> Installation()
    {
        var dependencies = Packages.ToDictionary(entry => entry.Key,
            entry => $"../../{entry.Key}/{entry.Value}/{PackageId.Entry}");
        yield return (ProjectManifest.ManifestFileName, Encode(new { dependencies }));
        foreach (var (path, text) in Files)
            yield return (path, Utf8.GetBytes(text));
    }
}
