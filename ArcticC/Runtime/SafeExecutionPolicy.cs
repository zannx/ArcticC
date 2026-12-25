using System.Security;
using System.Text;
using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

// A run spans module expansion and execution. ExecutionContext carries the same
// counters into workers and HTTP handlers, without changing unrelated runs or cwd.
internal static class SafeExecutionPolicy
{
    private const int MiB = 1024 * 1024;
    private static readonly AsyncLocal<Run?> Current = new();

    private sealed class Run(string root, bool allowWrite, bool allowNetwork, Run? previous) : IDisposable
    {
        internal readonly string Root = root;
        internal readonly bool AllowWrite = allowWrite;
        internal readonly bool AllowNetwork = allowNetwork;
        internal LinuxProject? Linux;
        internal long ReadBytesLeft = 32 * MiB;
        internal long WriteBytesLeft = 32 * MiB;
        internal int WritesLeft = 1024;

        public void Dispose()
        {
            if (Current.Value == this)
            {
                Current.Value = previous;
                Linux?.Dispose();
            }
        }
    }

    internal static string? ProjectRoot => Current.Value?.Root;
    internal static LinuxProject? Linux => Current.Value?.Linux;

    internal static LinuxProject? PinLinuxProject()
    {
        Run run = Current.Value ?? throw new InvalidOperationException("Missing project boundary.");
        return run.Linux ??= LinuxProject.Pin(run.Root);
    }

    internal static bool IsFile(string path) => Linux?.Exists(path, FileAttributes.Normal) ?? File.Exists(path);
    internal static bool IsDirectory(string path) => Linux?.Exists(path, FileAttributes.Directory) ?? Directory.Exists(path);
    internal static FileAttributes Attributes(string path) => Linux?.Attributes(path) ?? File.GetAttributes(path);
    internal static IEnumerable<string> Entries(string path) =>
        Linux?.Entries(path) ?? Directory.EnumerateFileSystemEntries(path);

    internal static IDisposable Enter(string projectRoot, bool allowWrite, bool allowNetwork)
    {
        string root = ValidateLocation(projectRoot, new SourceSpan(1, 1), directory: true);
        return Current.Value = new Run(root, allowWrite, allowNetwork, Current.Value);
    }

    // Validate before probing whether the entry is a directory. Probing a UNC
    // name or a junction can itself contact a remote host.
    internal static (string Root, string Path) ResolveEntry(string entry, SourceSpan span)
    {
        string full = ValidateLocation(entry, span, directory: false);
        if (!Directory.Exists(full))
            return (Path.GetDirectoryName(full)!, full);

        string main = ProjectWorkspace.MainFileName;
        string flat = CheckComponents(full, main, span, requireDirectory: false);
        if (File.Exists(flat))
            return (full, flat);
        string split = CheckComponents(full, Path.Combine(ProjectWorkspace.SourceDirectoryName, main), span, requireDirectory: false);
        if (File.Exists(split))
            return (full, split);
        throw new FileNotFoundException($"Expected main.arcticc or src/main.arcticc in '{full}'.");
    }

    private static string ValidateLocation(string location, SourceSpan span, bool directory)
    {
        try
        {
            ValidateSpelling(location, span);
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
            string volume = Path.GetPathRoot(full)!;
            if (full == volume || OperatingSystem.IsWindows() &&
                (volume.Length != 3 || new DriveInfo(volume).DriveType == DriveType.Network))
                throw new LanguageException(span, "Safe mode requires a local project directory below the filesystem root.");
            return CheckComponents(volume, full[volume.Length..], span, requireDirectory: directory);
        }
        catch (Exception ex) when (IsPathError(ex))
        {
            throw new LanguageException(span, $"Safe mode cannot verify the project directory. {ex.Message}");
        }
    }

    internal static void DemandOperation(string operation, SourceSpan span)
    {
        if (Current.Value is not Run run)
            return;

        if (operation.StartsWith("sqlite.", StringComparison.Ordinal))
            throw new LanguageException(span, "Safe mode blocks SQLite access.");
        if (!run.AllowNetwork && operation != "http.valueType" &&
            (operation.StartsWith("net.", StringComparison.Ordinal) || operation.StartsWith("http.", StringComparison.Ordinal)))
            throw new LanguageException(span, $"Safe mode blocks network operation '{operation}'. Use --allow-network to enable it.");
        if (operation is "__fs_writeText" or "fs.writeText" or "fs.makeDirectory")
            DemandWrite(run, span);
    }

    private static void DemandWrite(Run run, SourceSpan span)
    {
        if (!run.AllowWrite)
            throw new LanguageException(span, "Safe mode blocks file writes. Use --allow-write to enable writes inside the project.");
    }

    internal static string ResolvePath(string path, SourceSpan span, bool write = false, string? baseDirectory = null)
    {
        if (Current.Value is not Run run)
            return path;

        if (write)
            DemandWrite(run, span);

        try
        {
            ValidateSpelling(path, span);
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, baseDirectory ?? run.Root));
            string relative = Path.GetRelativePath(run.Root, full);
            if (Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new LanguageException(span, "Safe mode blocks paths outside the project directory.");

            // Writes stage a temporary file beside the destination. Never let the
            // destination be the root itself, even when it is an existing directory.
            if (write && relative == ".")
                throw new LanguageException(span, "Safe mode blocks replacing the project directory.");

            if (run.Linux is { } project)
            {
                // openat2 checks all components at once. Actual operations
                // repeat their own lookup and keep the result pinned.
                try { project.Attributes(full); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
                return full;
            }

            // Rebuild using the trusted spelling of the root, including on volumes
            // with case-sensitive directories on an otherwise case-insensitive OS.
            CheckDirectory(run.Root, span);
            return relative == "." ? run.Root : CheckComponents(run.Root, relative, span, requireDirectory: false);
        }
        catch (Exception ex) when (IsPathError(ex))
        {
            throw new LanguageException(span, $"Safe mode cannot verify the path. {ex.Message}");
        }
    }

    private static void ValidateSpelling(string path, SourceSpan span)
    {
        // Reject UNC, device namespaces, drive-relative paths, alternate streams,
        // reserved DOS names and ambiguous trailing spaces/dots before normalization.
        if (string.IsNullOrWhiteSpace(path) || path.Length > 32767 ||
            path is ['/' or '\\', '/' or '\\', ..] ||
            Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path))
            throw new LanguageException(span, "Safe mode requires a local file or directory path.");

        int start = Path.GetPathRoot(path)!.Length;
        foreach (string part in path[start..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            if (part is not ("" or "." or "..") && !ProjectEntries.IsValidName(part))
                throw new LanguageException(span, "Safe mode requires ordinary local file and directory names.");
    }

    private static void CheckDirectory(string directory, SourceSpan span)
    {
        if ((File.GetAttributes(directory) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device))
            != FileAttributes.Directory)
            throw new LanguageException(span, "Safe mode requires a project directory without links or devices.");
    }

    private static string CheckComponents(string root, string relative, SourceSpan span, bool requireDirectory)
    {
        string path = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            if (requireDirectory)
            {
                CheckDirectory(path, span);
                continue;
            }

            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // A missing component is valid for exists checks and new files.
                return Path.Combine(root, relative);
            }

            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                (attributes & FileAttributes.Directory) == 0 && !SafeFileMetadata.IsRegularFile(path))
                throw new LanguageException(span, "Safe mode blocks links and special files.");
        }
        return path;
    }

    private static bool IsPathError(Exception ex) =>
        ex is IOException or ArgumentException or NotSupportedException or SecurityException or UnauthorizedAccessException;

    internal static string ReadSource(string path, SourceSpan span)
    {
        if (Current.Value is null)
            return File.ReadAllText(path);

        using var content = new MemoryStream(ReadBytes(path, span, source: true));
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static byte[] ReadBytes(string path, SourceSpan span, bool source = false)
    {
        if (Current.Value is not Run run)
            return File.ReadAllBytes(path);

        path = ResolvePath(path, span);
        using var file = run.Linux?.OpenRead(path) ?? File.OpenRead(path);
        long length = file.Length;
        int maximumMiB = source ? 4 : 16;
        if (length > maximumMiB * MiB)
            throw new LanguageException(span, $"Safe mode limits this file to {maximumMiB} MiB.");
        if (Interlocked.Add(ref run.ReadBytesLeft, -length) < 0)
            throw new LanguageException(span, "Safe mode limits reads to 32 MiB per run.");

        byte[] bytes = new byte[length];
        file.ReadExactly(bytes);
        return bytes;
    }

    internal static void ReserveWrite(int bytes, SourceSpan span)
    {
        if (Current.Value is not Run run)
            return;
        DemandWrite(run, span);
        if (bytes > 16 * MiB)
            throw new LanguageException(span, "Safe mode limits each file write to 16 MiB.");
        if (Interlocked.Decrement(ref run.WritesLeft) < 0)
            throw new LanguageException(span, "Safe mode limits writes and directory creation to 1024 operations per run.");
        if (Interlocked.Add(ref run.WriteBytesLeft, -bytes) < 0)
            throw new LanguageException(span, "Safe mode limits writes to 32 MiB per run.");
    }
}
