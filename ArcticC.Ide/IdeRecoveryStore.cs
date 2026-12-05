using System.Security;
using System.Text.Json;

namespace ArcticC.Ide;

internal sealed record IdeRecoverySnapshot(
    Guid DocumentId,
    string? FilePath,
    string Text,
    string? Baseline,
    int SelectionStart,
    int SelectionLength,
    string? Name = null,
    bool IsVisualLayout = false,
    bool FileWasMissing = false,
    string? Newline = null);

internal sealed record IdeRecoveryCandidate(Guid SessionId, IdeRecoverySnapshot Snapshot, DateTime LastWriteUtc);

internal sealed class IdeRecoveryStore : IDisposable
{
    private const string LockFileName = "active.lock";
    private static readonly EnumerationOptions ScanOptions = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
    };
    private static readonly JsonSerializerOptions SnapshotFormat = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly object gate = new();
    private readonly string root;
    private readonly Guid sessionId = Guid.NewGuid();
    private readonly string sessionDirectory;
    private readonly string lockPath;
    private FileStream? sessionLock;

    internal IdeRecoveryStore(string? rootDirectory = null)
    {
        root = Path.GetFullPath(rootDirectory ?? DefaultRoot());
        Directory.CreateDirectory(root);
        if (!IsOrdinaryDirectory(root))
            throw new IOException("Mapa za osnutke mora biti navadna mapa.");

        sessionDirectory = SessionDirectory(sessionId);
        Directory.CreateDirectory(sessionDirectory);
        lockPath = Path.Combine(sessionDirectory, LockFileName);
        sessionLock = new FileStream(lockPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
    }

    internal void Save(IdeRecoverySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsValid(snapshot))
            throw new ArgumentException("Neveljaven osnutek IDE.", nameof(snapshot));

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(sessionLock is null, this);
            string destination = SnapshotPath(sessionDirectory, snapshot.DocumentId);
            string temporary = Path.Combine(sessionDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsTemporary = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    JsonSerializer.Serialize(stream, snapshot, SnapshotFormat);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                if (ownsTemporary)
                    TryDelete(temporary);
            }
        }
    }

    internal void Remove(Guid documentId)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("Osnutek nima identifikatorja.", nameof(documentId));

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(sessionLock is null, this);
            string path = SnapshotPath(sessionDirectory, documentId);
            if (IsOrdinaryFile(path))
                File.Delete(path);
        }
    }

    internal IReadOnlyList<IdeRecoveryCandidate> FindAbandoned()
    {
        var candidates = new List<IdeRecoveryCandidate>();
        foreach (string directory in Directory.EnumerateDirectories(root, "*", ScanOptions))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out Guid id) ||
                id == Guid.Empty || id == sessionId)
                continue;

            using FileStream? abandoned = TryLockAbandoned(directory);
            if (abandoned is null)
                continue;

            foreach (string path in Directory.EnumerateFiles(directory, "*.json", ScanOptions))
            {
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out Guid documentId) &&
                    ReadCandidate(path, id, documentId) is { } candidate)
                    candidates.Add(candidate);
            }
        }

        candidates.Sort((left, right) => right.LastWriteUtc.CompareTo(left.LastWriteUtc));
        return candidates;
    }

    internal void RemoveAbandoned(IdeRecoveryCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.SessionId == Guid.Empty || candidate.SessionId == sessionId ||
            candidate.Snapshot.DocumentId == Guid.Empty)
            return;

        string directory = SessionDirectory(candidate.SessionId);
        using FileStream? abandoned = TryLockAbandoned(directory);
        if (abandoned is null)
            return;

        string path = SnapshotPath(directory, candidate.Snapshot.DocumentId);
        if (ReadCandidate(path, candidate.SessionId, candidate.Snapshot.DocumentId) == candidate)
            File.Delete(path);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (sessionLock is null)
                return;

            sessionLock.Dispose();
            sessionLock = null;
            try
            {
                // Keep the lock marker while drafts exist so another session can recover them.
                if (Directory.EnumerateFileSystemEntries(sessionDirectory).Any(path =>
                        !string.Equals(path, lockPath, StringComparison.OrdinalIgnoreCase)))
                    return;

                File.Delete(lockPath);
                Directory.Delete(sessionDirectory);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                // Another window might be checking this session. Keeping its empty directory is harmless.
            }
        }
    }

    private static FileStream? TryLockAbandoned(string directory)
    {
        string path = Path.Combine(directory, LockFileName);
        try
        {
            if (!IsOrdinaryDirectory(directory) || !IsOrdinaryFile(path))
                return null;

            // Busy sessions are skipped instead of waiting for their owners to exit.
            return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return null;
        }
    }

    private static IdeRecoveryCandidate? ReadCandidate(string path, Guid sessionId, Guid documentId)
    {
        try
        {
            if (!IsOrdinaryFile(path))
                return null;

            using var stream = File.OpenRead(path);
            IdeRecoverySnapshot? snapshot = JsonSerializer.Deserialize<IdeRecoverySnapshot>(stream, SnapshotFormat);
            return snapshot is not null && snapshot.DocumentId == documentId && IsValid(snapshot)
                ? new IdeRecoveryCandidate(sessionId, snapshot, File.GetLastWriteTimeUtc(path))
                : null;
        }
        catch (Exception exception) when (IsFileError(exception) || exception is JsonException)
        {
            return null;
        }
    }

    private static bool IsValid(IdeRecoverySnapshot snapshot) =>
        snapshot.DocumentId != Guid.Empty && snapshot.Text is not null &&
        (snapshot.FilePath is null || Path.IsPathFullyQualified(snapshot.FilePath));

    private static bool IsOrdinaryFile(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    private static bool IsOrdinaryDirectory(string path) =>
        Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    private string SessionDirectory(Guid id) => Path.Combine(root, id.ToString("N"));

    private static string SnapshotPath(string directory, Guid id) =>
        Path.Combine(directory, id.ToString("N") + ".json");

    private static string DefaultRoot()
    {
        string? localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localData) || !Path.IsPathFullyQualified(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new IOException("Mapa z lokalnimi podatki uporabnika ni na voljo.");

        return Path.Combine(localData, "ArcticC", "ide-recovery");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (IsFileError(exception)) { }
    }

    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException;
}
