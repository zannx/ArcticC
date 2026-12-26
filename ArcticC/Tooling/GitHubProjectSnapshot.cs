using ArcticC.Projects;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcticC.Tooling;

// A project upload never walks the disk a second time after local review.
// Only bytes explicitly selected from this snapshot can reach the publisher.
internal sealed class GitHubProjectSnapshot
{
    private const int FileLimit = 256;
    private const int ByteLimit = 4 * 1024 * 1024;
    private const int SingleFileLimit = 512 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "node_modules", "dist", "build", "vendor", "packages", "private", "secrets",
    };
    private static readonly Regex Credentials = new(
        @"-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----|(?:gh[pousr]_|github_pat_)[a-zA-Z0-9_]{20,}",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal);
    private readonly List<string> blocked = [];
    internal IEnumerable<string> Paths => files.Keys;
    internal IReadOnlyList<string> Blocked => blocked;
    internal int IgnoredCount { get; private set; }
    internal int Size(string path) => files[path].Length;

    internal string Preview(string path) => GitHubCommand.DisplaySource(files[path]);

    internal static GitHubProjectSnapshot Capture(string directory, CancellationToken token = default)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists || root.Parent is null || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Izberi lokalno mapo projekta brez simbolne povezave.");

        var snapshot = new GitHubProjectSnapshot();
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int total = 0, entries = 0, rules = 0;
        Visit(root, "", 0);
        token.ThrowIfCancellationRequested();
        if (rules != 0 && candidates.Count != 0)
        {
            var ignored = GitHubIgnore.Check(root.FullName, candidates, token);
            snapshot.IgnoredCount = ignored.Count;
            candidates.ExceptWith(ignored);
        }
        if (candidates.Count > FileLimit)
            throw new InvalidDataException("Predogled omogoča največ 256 datotek.");
        foreach (string relative in candidates.Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            string path = Path.Combine(root.FullName, relative);
            using var input = File.OpenRead(path);
            if (input.Length > SingleFileLimit || input.Length > ByteLimit - total)
                throw new InvalidDataException("Omejitvi predogleda sta 512 KiB na datoteko in 4 MiB skupaj.");
            byte[] bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            total += bytes.Length;
            string text;
            try { text = Utf8.GetString(bytes); }
            catch (DecoderFallbackException) { throw new InvalidDataException($"Pričakovan je UTF-8 v datoteki {relative}."); }
            if (text.Contains('\0'))
                throw new InvalidDataException($"Datoteka {relative} vsebuje binarne podatke.");
            if (Credentials.IsMatch(text))
                snapshot.blocked.Add(relative);
            else
                snapshot.files.Add(relative, bytes);
        }
        if (!snapshot.files.TryGetValue(ProjectManifest.ManifestFileName, out var manifest))
            throw new InvalidDataException("Za objavo je potreben berljiv arcticc.json brez zasebnih ključev.");
        ProjectManifest.Parse(manifest, Path.Combine(root.FullName, ProjectManifest.ManifestFileName));
        return snapshot;

        void Visit(DirectoryInfo folder, string prefix, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > 20)
                throw new InvalidDataException("Projekt ima več kot 20 ravni map.");
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (++entries > 10000)
                    throw new InvalidDataException("Preveč datotek. Izberi manjšo projektno mapo.");
                string name = entry.Name;
                if (name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase))
                {
                    if (entry is not FileInfo ruleFile || entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                        ruleFile.Length > SingleFileLimit || ++rules > FileLimit)
                        throw new InvalidDataException("Pravil .gitignore ni mogoče varno prebrati.");
                    continue;
                }
                if (name.StartsWith('.') || (entry.Attributes & (FileAttributes.ReparsePoint |
                        FileAttributes.Hidden | FileAttributes.System | FileAttributes.Device)) != 0)
                    continue;
                if (!ProjectEntries.IsValidName(name) || name.EnumerateRunes().Any(r =>
                    Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Control))
                    throw new InvalidDataException("Projekt vsebuje ime z neveljavnimi ali skritimi znaki.");
                string relative = prefix + name;
                if (entry is DirectoryInfo subdirectory)
                {
                    if (!ExcludedDirectories.Contains(name) &&
                        !File.Exists(Path.Combine(subdirectory.FullName, ".git")) &&
                        !Directory.Exists(Path.Combine(subdirectory.FullName, ".git")))
                        Visit(subdirectory, relative + "/", depth + 1);
                    continue;
                }
                if (!name.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase) &&
                    relative is not (ProjectManifest.ManifestFileName or PackageLock.FileName or "README.md" or "LICENSE" or "LICENSING.md"))
                    continue;

                if (!candidates.Add(relative))
                    throw new InvalidDataException("Imeni datotek se razlikujeta samo v velikosti črk.");
            }
        }
    }

    internal void ValidateSelection(IEnumerable<string> selected)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in selected)
        {
            if (!files.ContainsKey(path) || !result.Add(path))
                throw new InvalidDataException("Izberi datoteke iz predogleda.");
        }
        if (!result.Contains(ProjectManifest.ManifestFileName) ||
            !result.Any(path => path.EndsWith(".arcticc", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Označi arcticc.json in vsaj eno datoteko .arcticc.");
    }

    internal Dictionary<string, byte[]> SelectFiles(IEnumerable<string> selected)
    {
        string[] paths = selected.ToArray();
        ValidateSelection(paths);
        return paths.ToDictionary(path => path, path => files[path].ToArray(), StringComparer.Ordinal);
    }
}
