using System.Security;
using System.Text.Json;
using ArcticC.Projects;

namespace ArcticC.Ide;

internal static class RecentProjects
{
    private const int HistoryLimit = 8;
    private const long HistorySizeLimit = 2L * 1024 * 1024;
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    internal static IReadOnlyList<string> Read()
    {
        try
        {
            return HistoryPath() is { } path ? ReadHistory(path) : [];
        }
        catch (Exception exception) when (IsSettingsError(exception))
        {
            return [];
        }
    }

    internal static void Remember(string manifestPath)
    {
        if (ExistingManifestPath(manifestPath) is not { } manifest)
            return;

        string? pendingPath = null;
        try
        {
            if (HistoryPath() is not { } historyPath)
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(historyPath)!);

            // Hold the lock for the entire read/modify/write sequence across IDE instances.
            using var writeLock = AcquireWriteLock(historyPath + ".lock");
            string[] paths = ReadHistory(historyPath).Where(path => !PathComparer.Equals(path, manifest))
                .Prepend(manifest).Take(HistoryLimit).ToArray();

            string temporary = Path.ChangeExtension(historyPath, $"{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                pendingPath = temporary;
                JsonSerializer.Serialize(stream, paths);
            }
            File.Move(temporary, historyPath, overwrite: true);
            pendingPath = null;
        }
        catch (Exception exception) when (IsSettingsError(exception))
        {
            // Recent history is optional when settings storage is unavailable or busy.
        }
        finally
        {
            if (pendingPath is not null)
            {
                try { File.Delete(pendingPath); }
                catch (Exception exception) when (IsSettingsError(exception)) { }
            }
        }
    }

    private static IReadOnlyList<string> ReadHistory(string path)
    {
        try
        {
            // Allow another instance to publish new history while this stream reads the previous version.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > HistorySizeLimit)
                return [];

            var history = new List<string>(HistoryLimit);
            var seen = new HashSet<string>(PathComparer);
            foreach (string? item in JsonSerializer.Deserialize<string?[]>(stream) ?? [])
            {
                if (ExistingManifestPath(item) is { } manifest && seen.Add(manifest))
                {
                    history.Add(manifest);
                    if (history.Count == HistoryLimit)
                        break;
                }
            }
            return history;
        }
        catch (Exception exception) when (IsSettingsError(exception) || exception is JsonException)
        {
            return [];
        }
    }

    private static string? HistoryPath()
    {
        string? localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localData) || !Path.IsPathFullyQualified(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(localData) ? null : Path.Combine(localData, "ArcticC", "ide-recent-projects.json");
    }

    private static string? ExistingManifestPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return null;

        try
        {
            string fullPath = Path.GetFullPath(path);
            return PathComparer.Equals(Path.GetFileName(fullPath), ProjectManifest.ManifestFileName) && File.Exists(fullPath)
                ? fullPath : null;
        }
        catch (Exception exception) when (IsSettingsError(exception))
        {
            return null;
        }
    }

    private static FileStream AcquireWriteLock(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 4) { Thread.Sleep(20); }
        }
    }

    private static bool IsSettingsError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;
}
