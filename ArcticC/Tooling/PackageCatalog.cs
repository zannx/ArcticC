using ArcticC.Projects;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

// The curated channel pairs each public archive with a reviewed catalog entry.
// Source URLs are displayed only. No package metadata can redirect a download.
internal sealed record PackageCatalogEntry(
    string Name, string Version, string Summary, [property: JsonPropertyName("summary_sl")] string SummarySl,
    string Author, string Repository, string? Revision, string License, string Source, bool Bundled,
    string Sha256, Dictionary<string, string> Dependencies)
{
    internal const string RegistryUrl = "https://arcticc-playground.clean-gecko-7746.chatgpt.site/registry/";
    internal const string ProjectUrl = "https://github.com/zannx/ArcticC";

    internal static string Owner(string repository)
    {
        var match = Regex.Match(repository,
            @"\Ahttps://github\.com/([a-zA-Z0-9][a-zA-Z0-9-]{0,38})/([a-zA-Z0-9_.-]{1,100})\z");
        if (!match.Success || match.Groups[2].Value is "." or ".." ||
            repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected https://github.com/owner/repository.");
        return match.Groups[1].Value;
    }

    internal static void ValidateText(string text, bool optional = false, string field = "summary")
    {
        if ((!optional && text.Length == 0) || text.Trim() != text || text.EnumerateRunes().Count() > 180 ||
            text.EnumerateRunes().Any(r => r.Value != ' ' && Rune.GetUnicodeCategory(r) is
                UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or
                UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or
                UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator))
            throw new InvalidDataException($"Use a single printable {field} of up to 180 characters.");
    }

    internal static void ValidateRevision(string? revision)
    {
        if (revision?.Length != 40 || !revision.All(char.IsAsciiHexDigitLower) || revision.All(c => c == '0'))
            throw new InvalidDataException("Use a full 40-character Git commit SHA for --revision.");
    }

    internal static string Normalize(string text)
    {
        var result = new StringBuilder();
        foreach (Rune c in text.Normalize(NormalizationForm.FormD).EnumerateRunes())
            if (Rune.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                result.Append(Rune.ToLowerInvariant(c));
        return result.ToString();
    }

    internal bool Matches(string[] words)
    {
        string text = Normalize($"{Name}@{Version} @{Author} {License} {Summary} {SummarySl}");
        return words.All(word => text.Contains(word, StringComparison.Ordinal));
    }

    internal static Dictionary<string, PackageCatalogEntry> Load(byte[] bytes, IReadOnlyDictionary<string, string> index)
    {
        var catalog = new Dictionary<string, PackageCatalogEntry>(StringComparer.Ordinal);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Decode<PackageCatalogEntry[]>(bytes))
        {
            if (item == null)
                throw new InvalidDataException("Missing release metadata.");
            var id = PackageId.Parse(item.Name, item.Version);
            string key = id.ToString();
            if (!catalog.TryAdd(key, item) || !index.TryGetValue(key, out string? digest) || digest != item.Sha256)
                throw new InvalidDataException($"Duplicate release or catalog/index SHA-256 mismatch for {key}.");
            if (!owners.TryAdd(item.Name, item.Repository) &&
                !item.Repository.Equals(owners[item.Name], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Multiple repositories claim {item.Name}.");
            ValidateText(item.Summary);
            ValidateText(item.SummarySl, optional: true);
            if (item.License != "MIT" || item.Author != Owner(item.Repository))
                throw new InvalidDataException($"Invalid license or author for {key}.");

            bool bundled = item.Name is "telemetry" or "series";
            bool internalLibrary = bundled || item.Name == "sensor-units";
            if (item.Name != "sensor-units")
                ValidateRevision(item.Revision);
            string source = item.Name == "sensor-units"
                ? $"{ProjectUrl}/tree/master/community/registry/{item.Name}/{item.Version}"
                : $"{item.Repository}/tree/{item.Revision}" + (bundled ? "/community/" + item.Name : "");
            if (item.Source != source || item.Bundled != bundled ||
                (item.Name == "sensor-units" && item.Revision != null) ||
                internalLibrary != item.Repository.Equals(ProjectUrl, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid source metadata for {key}.");
            foreach (var (name, version) in item.Dependencies)
            {
                var dep = PackageId.Parse(name, version);
                if (!index.ContainsKey(dep.ToString()))
                    throw new InvalidDataException($"Missing dependency {dep} in the community catalog.");
            }
        }
        if (catalog.Count != index.Count)
            throw new InvalidDataException("Incomplete community catalog. Retry after the registry finishes updating.");
        return catalog;
    }
}
