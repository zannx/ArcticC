using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticC.Projects;

internal static partial class ProjectEntries
{
    private const string CrossVolumeMoveError = "Premikanje med različnimi nosilci ni podprto. Element lahko kopiraš.";

    internal static string Transfer(string sourcePath, string destinationDirectory, bool isFolder, bool move)
    {
        string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourcePath));
        string sourceParent = Path.GetDirectoryName(source)
            ?? throw new IOException("Korena pogona ni mogoče prenesti.");
        string destinationParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDirectory));
        ValidateDirectoryPath(sourceParent);
        ValidateDirectoryPath(destinationParent);

        if (GetUnlinkedAttributes(source).HasFlag(FileAttributes.Directory) != isFolder)
            throw new IOException("Izbrani element se je spremenil. Osveži Raziskovalec in poskusi znova.");
        if (isFolder && ContainsPath(source, destinationParent, isFolder: true))
            throw new IOException("Mape ni mogoče prilepiti vase ali v njeno podmapo.");

        bool sameFolder = ContainsPath(sourceParent, destinationParent, isFolder: false);
        if (sameFolder && move)
            return source;

        string name = Path.GetFileName(source);
        string destination = sameFolder ? FindCopyPath(destinationParent, name, isFolder) : GetNewPath(destinationParent, name);
        if (move)
        {
            if (!ContainsPath(Path.GetPathRoot(source)!, Path.GetPathRoot(destination)!, isFolder: false))
                throw new IOException(CrossVolumeMoveError);
            if (isFolder)
                WalkTransferDirectory(source);
            MoveTransferEntry(source, destination, isFolder);
        }
        else
        {
            StageAndCopy(source, destination, destinationParent, isFolder);
        }

        return destination;
    }

    private static string FindCopyPath(string directory, string name, bool isFolder)
    {
        string extension = isFolder ? string.Empty : Path.GetExtension(name);
        string stem = name[..^extension.Length];
        for (int index = 1; ; index++)
        {
            string suffix = index == 1 ? " - kopija" : $" - kopija ({index})";
            string candidate = Path.Combine(directory, stem + suffix + extension);
            if (!Path.Exists(candidate))
                return candidate;
        }
    }

    private static void StageAndCopy(string source, string destination, string destinationParent, bool isFolder)
    {
        string staging = Path.Combine(destinationParent, $".arcticc-transfer-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            string stagedEntry = Path.Combine(staging, "entry");
            if (isFolder)
            {
                Directory.CreateDirectory(stagedEntry);
                WalkTransferDirectory(source, (entry, attributes) =>
                {
                    string child = Path.Combine(stagedEntry, Path.GetRelativePath(source, entry));
                    if (attributes.HasFlag(FileAttributes.Directory))
                        Directory.CreateDirectory(child);
                    else
                        File.Copy(entry, child);
                });
            }
            else
            {
                File.Copy(source, stagedEntry);
            }

            MoveTransferEntry(stagedEntry, destination, isFolder);
        }
        finally
        {
            TryRemoveTransferStaging(staging);
        }
    }

    private static void MoveTransferEntry(string source, string destination, bool isFolder)
    {
        if (OperatingSystem.IsWindows())
        {
            // A Windows move must keep the original on failure, including when a volume differs.
            if (MoveFileEx(source, destination, flags: 0))
                return;
            var failure = new Win32Exception(Marshal.GetLastPInvokeError());
            throw new IOException(failure.NativeErrorCode == 17
                ? CrossVolumeMoveError
                : $"Elementa ni bilo mogoče premakniti. {failure.Message}", failure);
        }

        if (isFolder)
            Directory.Move(source, destination);
        else
            File.Move(source, destination, overwrite: false);
    }

    private static void ValidateDirectoryPath(string directory)
    {
        var ancestors = new Stack<string>();
        for (string? path = directory; path is not null; path = Path.GetDirectoryName(path))
            ancestors.Push(path);

        while (ancestors.TryPop(out string? path))
        {
            if (!GetUnlinkedAttributes(path).HasFlag(FileAttributes.Directory))
                throw new DirectoryNotFoundException("Izbrana mapa ni dostopna.");
        }
    }

    private static FileAttributes GetUnlinkedAttributes(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Prenos simbolne povezave ali priklopne točke ni podprt. {path}");
        return attributes;
    }

    private static void WalkTransferDirectory(string directory, Action<string, FileAttributes>? visit = null)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out string? parent))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(parent))
            {
                FileAttributes attributes = GetUnlinkedAttributes(entry);
                visit?.Invoke(entry, attributes);
                if (attributes.HasFlag(FileAttributes.Directory))
                    pending.Push(entry);
            }
        }
    }

    private static void TryRemoveTransferStaging(string staging)
    {
        try
        {
            // Delete only the temporary directory created under the validated destination parent.
            ValidateDirectoryPath(staging);
            WalkTransferDirectory(staging, (entry, attributes) =>
            {
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
            });
            Directory.Delete(staging, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string source, string destination, uint flags);
}
