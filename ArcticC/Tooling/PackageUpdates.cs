using ArcticC.Projects;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArcticC.Tooling;

// Version policies are selectors, never persisted ranges. The manifest and lock
// still contain exact pins which older ArcticC releases can read.
internal static class PackageUpdates
{
    internal sealed record Row(string Name, string Current, string Patch, string Minor, string Latest,
        string Recommended, string RecommendedSha256);

    internal static IReadOnlyList<Row> Available(IReadOnlyDictionary<string, string> roots,
        PackageRegistry registry, string? name)
    {
        if (name != null)
        {
            PackageId.ValidateName(name);
            if (!roots.ContainsKey(name))
                throw new InvalidDataException($"'{name}' is not a direct package dependency.");
        }

        // Search validates the entire community catalog against its registry index.
        // Each group is already sorted by descending numeric version.
        var releases = registry.Search("").Where(id => roots.ContainsKey(id.Name)).ToLookup(id => id.Name);
        var rows = new List<Row>();
        foreach (var (key, version) in roots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (name != null && name != key)
                continue;
            var current = Version.Parse(version);
            var options = releases[key];
            _ = registry.Digest(new PackageId(key, version));
            string latest = options.First().Version;
            string minor = options.First(id => Version.Parse(id.Version).Major == current.Major).Version;
            string patch = options.First(id =>
            {
                Version v = Version.Parse(id.Version);
                return v.Major == current.Major && v.Minor == current.Minor;
            }).Version;
            string recommended = current.Major == 0 ? patch : minor;
            rows.Add(new Row(key, version, patch, minor, latest, recommended,
                registry.Digest(new PackageId(key, recommended))));
        }
        return rows;
    }

    internal static void Report(IReadOnlyList<Row> rows, bool json, TextWriter output)
    {
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(rows, PackageFiles.Json));
            return;
        }
        foreach (var item in rows)
            output.WriteLine($"{item.Name}@{item.Current}  patch {item.Patch}  minor {item.Minor}  " +
                $"latest {item.Latest}  recommended {item.Recommended}");
        if (rows.All(row => row.Current == row.Latest))
            output.WriteLine("All direct dependencies are up to date.");
    }

    internal static bool Select(JsonObject data, IReadOnlyList<Row> rows, string? policy,
        PackageId? exact, PackageRegistry registry, string? digest)
    {
        bool changed = false;
        foreach (var row in rows)
        {
            string target = exact?.Version ?? policy switch
            {
                "--patch" => row.Patch,
                "--minor" => row.Minor,
                "--latest" => row.Latest,
                _ => row.Recommended
            };
            var id = new PackageId(row.Name, target);
            if (Version.Parse(target) < Version.Parse(row.Current))
                throw new InvalidDataException($"Cannot downgrade {row.Name}@{row.Current} to {target} with upgrade. Use 'pkg add' instead.");
            _ = registry.Digest(id);
            if (digest != null)
                registry.Require(id, digest);
            if (target != row.Current)
            {
                data["packages"]![row.Name] = target;
                changed = true;
            }
        }
        return changed;
    }

    internal static void Describe(PackageLock before, PackageLock after, bool dryRun, TextWriter output)
    {
        foreach (var (name, version) in after.Roots)
        {
            string previous = before.Roots[name];
            if (version != previous)
                output.WriteLine($"{name}@{previous} -> {name}@{version}  SHA-256 {after.Packages[$"{name}@{version}"].Sha256}");
        }
        foreach (var (key, pin) in after.Packages)
        {
            var id = PackageId.Parse(key);
            if (!before.Packages.ContainsKey(key) && after.Roots.GetValueOrDefault(id.Name) != id.Version)
                output.WriteLine($"+ {key} (transitive)  SHA-256 {pin.Sha256}");
        }
        foreach (string key in before.Packages.Keys.Order(StringComparer.Ordinal))
            if (!after.Packages.ContainsKey(key))
                output.WriteLine($"- {key} (removed from lock)");
        output.WriteLine(dryRun ? "Dry run. No files written." : "Updated manifest and lock file.");
    }
}
