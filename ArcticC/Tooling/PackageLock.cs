using ArcticC.Projects;
using System.Text.Json.Nodes;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

internal sealed record LockedPackage(string Sha256, Dictionary<string, string> Packages);

internal sealed record PackageLock(string Format, Dictionary<string, string> Roots, Dictionary<string, LockedPackage> Packages)
{
    internal const string FileName = "arcticc.lock.json";
    private const string CurrentFormat = "arcticc-lock-v1";

    internal static PackageLock Load(byte[] bytes)
    {
        var result = Decode<PackageLock>(bytes);
        if (result.Format != CurrentFormat)
            throw new InvalidDataException($"Unsupported {FileName} format.");
        foreach (var (spec, package) in result.Packages)
        {
            _ = PackageId.Parse(spec);
            if (package == null)
                throw new InvalidDataException($"Invalid lock entry for {spec}.");
            PackageRegistry.ValidateHash(package.Sha256);
            foreach (var (name, version) in package.Packages)
                _ = PackageId.Parse(name, version);
        }
        foreach (var (name, version) in result.Roots)
            _ = PackageId.Parse(name, version);
        return result;
    }

    internal static byte[] Restore(string root, IReadOnlyDictionary<string, string> roots,
        PackageRegistry registry, byte[]? original, bool locked, bool remove)
    {
        var previous = original == null ? null : Load(original);
        if (locked && previous == null)
            throw new InvalidDataException($"Missing {FileName}. Run 'arcticc pkg restore' first.");

        var packages = new Dictionary<string, LockedPackage>();
        var pending = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var visiting = new List<string>();
        int total = 0;
        var direct = new Dictionary<string, string>(roots.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        foreach (var (name, version) in direct)
            Visit(PackageId.Parse(name, version));

        var result = new PackageLock(CurrentFormat, direct,
            new(packages.OrderBy(pair => pair.Key, StringComparer.Ordinal)));
        byte[] updated = Encode(result);
        bool unchanged = original != null && JsonNode.DeepEquals(JsonNode.Parse(Text(original)), JsonNode.Parse(updated));
        if (locked && !unchanged)
            throw new InvalidDataException($"{FileName} does not match the project. Run 'arcticc pkg restore'.");

        // Resolve and validate the entire graph, including all existing files,
        // before installing anything. Never overwrite edited source in the cache.
        foreach (var (path, contents) in pending)
            Save(path, contents);
        return unchanged ? original! : updated;

        void Visit(PackageId id)
        {
            string key = id.ToString();
            if (visiting.Contains(key))
                throw new InvalidDataException($"Cyclic package dependency: {string.Join(" -> ", visiting.Append(key))}.");
            if (packages.ContainsKey(key))
                return;
            if (visiting.Count >= 64 || packages.Count >= 256)
                throw new InvalidDataException("Exceeded 64 nested dependencies or 256 distinct packages.");

            LockedPackage? pinned = previous?.Packages.GetValueOrDefault(key);
            if (locked && pinned == null)
                throw new InvalidDataException($"Missing lock entry for '{key}'.");
            visiting.Add(key);

            // Removing a root only prunes unreachable pins. No registry access
            // is necessary when the remaining graph is already locked.
            LockedPackage entry = remove && pinned != null ? pinned : Download(id, pinned);
            packages.Add(key, entry);
            foreach (var (name, version) in entry.Packages)
                Visit(PackageId.Parse(name, version));
            visiting.RemoveAt(visiting.Count - 1);
        }

        LockedPackage Download(PackageId id, LockedPackage? pinned)
        {
            byte[] bytes = registry.Fetch(id);
            if ((total += bytes.Length) > 64 * 1024 * 1024)
                throw new InvalidDataException("Package graph exceeds 64 MiB.");

            string hash = PackageRegistry.Hash(bytes);
            if (pinned != null && pinned.Sha256 != hash)
                throw new InvalidDataException($"SHA-256 mismatch for {id}. Refusing modified registry content.");
            var archive = PackageArchive.Open(id, bytes);
            foreach (var (file, contents) in archive.Installation())
            {
                string path = Resolve(root, $"{PackageId.Cache}/{id.Name}/{id.Version}/{file}");
                if (Directory.Exists(path))
                    throw new IOException($"Expected a regular file at '{path}'.");
                if (File.Exists(path))
                {
                    if (!Read(path).AsSpan().SequenceEqual(contents))
                        throw new InvalidDataException($"Installed file '{path}' differs from {id}. Move it aside and restore again.");
                }
                else
                    pending.Add(path, contents);
            }
            return new LockedPackage(hash, archive.Packages);
        }
    }
}
