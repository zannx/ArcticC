using ArcticC.Projects;
using System.Security.Cryptography;
using System.Text.Json;
using static ArcticC.Tooling.PackageFiles;

namespace ArcticC.Tooling;

internal sealed class PackageRegistry
{
    private const string IndexFile = "index.json";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        MaxResponseContentBufferSize = MaxBytes,
        Timeout = TimeSpan.FromSeconds(30)
    };
    private readonly string? _directory;
    private readonly Uri? _url;
    private readonly bool _bundled;
    private SortedDictionary<string, string>? _index;

    internal PackageRegistry(string? location, bool bundled = false)
    {
        if (bundled)
        {
            _bundled = true;
            return;
        }
        location ??= Environment.GetEnvironmentVariable("ARCTICC_REGISTRY");
        if (string.IsNullOrWhiteSpace(location))
        {
            location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".arcticc", "registry");
            // Choose one registry for the entire graph. Never fill gaps in a configured registry.
            _bundled = !Directory.Exists(location);
        }

        if (location.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(location.TrimEnd('/') + "/", UriKind.Absolute, out _url) ||
                (_url.Scheme != "https" && !(_url.Scheme == "http" && _url.IsLoopback)) ||
                _url.UserInfo.Length != 0 || _url.Query.Length != 0 || _url.Fragment.Length != 0)
                throw new ArgumentException("Use a registry directory, HTTPS URL, or loopback HTTP URL without credentials, query or fragment.");
        }
        else
            _directory = Path.GetFullPath(location);
    }

    private byte[] Fetch(string relative)
    {
        if (_bundled)
            return Bundled.Value.TryGetValue(relative, out byte[]? data) ? data
                : throw new InvalidDataException($"No '{relative}' in the bundled libraries. Select a registry with --registry.");
        if (_url == null)
            return Read(Resolve(_directory!, relative));

        using var response = Client.GetAsync(new Uri(_url, relative)).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    private static string ArchivePath(PackageId id) => $"{id.Name}/{id.Version}.json";

    // Encode the single-module examples exactly like 'pkg publish', including their MIT notices.
    private static readonly Lazy<Dictionary<string, byte[]>> Bundled = new(() =>
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var index = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var assembly = typeof(PackageRegistry).Assembly;
        foreach (var name in new[] { "series", "telemetry" })
        {
            string Resource(string file)
            {
                using var stream = assembly.GetManifestResourceStream($"ArcticC.Registry.{name}.{file}")
                    ?? throw new InvalidDataException($"Missing bundled resource for {name}.");
                using var reader = new StreamReader(stream, Utf8);
                return reader.ReadToEnd();
            }

            using var manifest = JsonDocument.Parse(Resource(ProjectManifest.ManifestFileName));
            var root = manifest.RootElement;
            var id = PackageId.Parse(name, root.GetProperty("package").GetProperty("version").GetString());
            var archive = new PackageArchive(name, id.Version, new(), new() { [PackageId.Entry] = Resource(PackageId.Entry) });
            if (root.TryGetProperty("packages", out var packages))
                foreach (var dep in packages.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    archive.Packages.Add(dep.Name, PackageId.Parse(dep.Name, dep.Value.GetString()).Version);
            byte[] data = Encode(archive);
            files.Add(ArchivePath(id), data);
            index.Add(id.ToString(), Hash(data));
        }
        files.Add(IndexFile, Encode(index));
        return files;
    });

    internal byte[] Fetch(PackageId id)
    {
        byte[] bytes = Fetch(ArchivePath(id));
        if (_index != null && _index.TryGetValue(id.ToString(), out string? digest) && Hash(bytes) != digest)
            throw new InvalidDataException($"SHA-256 mismatch for {id} in the registry index.");
        return bytes;
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static SortedDictionary<string, string> ReadIndex(byte[] bytes)
    {
        var index = Decode<Dictionary<string, string>>(bytes);
        foreach (var (spec, hash) in index)
        {
            _ = PackageId.Parse(spec);
            ValidateHash(hash);
        }
        return new(index, StringComparer.Ordinal);
    }

    internal static void ValidateHash(string? hash)
    {
        if (hash?.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("Expected a lowercase SHA-256 digest.");
    }

    internal IEnumerable<PackageId> Search(string term) =>
        (_index ??= ReadIndex(Fetch(IndexFile))).Keys.Select(PackageId.Parse)
            .Where(id => id.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(id => id.Name, StringComparer.Ordinal)
            .ThenByDescending(id => Version.Parse(id.Version));

    internal PackageId Latest(string name)
    {
        PackageId.ValidateName(name);
        return Search(name).FirstOrDefault(id => id.Name == name) is { Version: not null } result
            ? result
            : throw new InvalidDataException($"No versions of '{name}' found in registry.");
    }

    internal void Publish(PackageId id, byte[] bytes)
    {
        if (_directory == null)
            throw new InvalidOperationException("Publish to a writable registry directory. Web registries are read-only.");

        Directory.CreateDirectory(_directory);
        using var writer = new FileStream(Resolve(_directory, ".arcticc-publish.lock"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        string indexPath = Resolve(_directory, IndexFile);
        byte[]? original = Existing(indexPath);
        var index = original == null ? new(StringComparer.Ordinal) : ReadIndex(original);
        string archive = Resolve(_directory, ArchivePath(id));
        if (index.ContainsKey(id.ToString()) || File.Exists(archive))
            throw new InvalidDataException($"{id} already exists. Increment the version to publish new contents.");

        index.Add(id.ToString(), Hash(bytes));
        byte[] updated = Encode(index);
        Save(archive, bytes);
        try { Save(indexPath, updated, original); }
        catch
        {
            if (Read(archive).AsSpan().SequenceEqual(bytes))
                File.Delete(archive);
            throw;
        }
    }
}
