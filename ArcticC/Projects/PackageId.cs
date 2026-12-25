namespace ArcticC.Projects;

internal readonly record struct PackageId(string Name, string Version)
{
    internal const string Entry = "lib.arcticc";
    internal const string Cache = ".arcticc/packages";

    internal static void ValidateName(string name)
    {
        if (name.Length > 64 || !ProjectManifest.IsProcessApplicationName(name) || !ProjectEntries.IsValidName(name))
            throw new InvalidDataException($"Invalid package name '{name}'. Use a lowercase ASCII letter, then lowercase letters, digits, '-' or '_' (64 characters maximum).");
    }

    internal static PackageId Parse(string name, string? version)
    {
        ValidateName(name);
        if (!System.Version.TryParse(version, out var parsed) || parsed.Build < 0 ||
            parsed.Revision >= 0 || parsed.ToString() != version)
            throw new InvalidDataException($"Package '{name}' requires an exact version such as 1.2.3.");
        return new PackageId(name, version!);
    }

    internal static PackageId Parse(string spec)
    {
        int separator = spec.IndexOf('@');
        if (separator <= 0)
            throw new InvalidDataException($"Expected name@version, got '{spec}'.");
        return Parse(spec[..separator], spec[(separator + 1)..]);
    }

    internal string EntryPath(string root) =>
        Path.GetFullPath(Path.Combine(root, Cache, Name, Version, Entry));

    internal static bool IsCacheDirectory(string path) =>
        Path.GetFileName(path).Equals("packages", StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileName(Path.GetDirectoryName(path))?.Equals(".arcticc", StringComparison.OrdinalIgnoreCase) == true;

    public override string ToString() => $"{Name}@{Version}";
}
