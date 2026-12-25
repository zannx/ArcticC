using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Runtime;

// Keep a single descriptor for the project throughout a safe CLI run. Lookups
// start at this inode even if someone changes the spelling of its ancestors.
internal sealed class LinuxProject : IDisposable
{
    private const int OpenAt2Number = 437, AtCurrentDirectory = -100;
    private const ulong PathOnly = 0x200000, CloseOnExec = 0x80000;
    private const ulong NoCrossDevice = 1, NoSymlinks = 4, Beneath = 8;
    private readonly string root;
    internal SafeFileHandle Handle { get; }

    private LinuxProject(string root, int fd)
    {
        this.root = root;
        Handle = new SafeFileHandle(fd, ownsHandle: true);
    }

    public void Dispose() => Handle.Dispose();

    internal static LinuxProject? Pin(string root)
    {
        // The selected project itself may live on a different mount from /.
        // All lookups below it, including bind mounts, must stay on that mount.
        var how = new OpenHow { Flags = PathOnly | CloseOnExec, Resolve = NoSymlinks };
        long fd = OpenAt2(OpenAt2Number, AtCurrentDirectory, root, ref how, 24);
        if (fd < 0 && Marshal.GetLastPInvokeError() == 38) return null; // ENOSYS
        if (fd < 0) throw Error(root);
        var project = new LinuxProject(root, (int)fd);
        try
        {
            if (SafeFileMetadata.LinuxAttributes(project.Handle) != FileAttributes.Directory)
                throw new IOException("Safe mode requires a directory for the project root.");
            return project;
        }
        catch { project.Dispose(); throw; }
    }

    private SafeFileHandle Open(string path)
    {
        string relative = Path.GetRelativePath(root, path);
        var how = new OpenHow { Flags = PathOnly | CloseOnExec, Resolve = Beneath | NoCrossDevice | NoSymlinks };
        long fd = OpenAt2(OpenAt2Number, Handle, relative, ref how, 24);
        if (fd < 0) throw Error(path);
        return new SafeFileHandle((nint)fd, ownsHandle: true);
    }

    internal FileAttributes Attributes(string path)
    {
        using var entry = Open(path);
        return SafeFileMetadata.LinuxAttributes(entry);
    }

    internal bool Exists(string path, FileAttributes type)
    {
        try { return Attributes(path) == type; }
        catch (IOException) { return false; }
    }

    // O_PATH doesn't interact with devices or block on a FIFO. Reopen only
    // after checking the actual inode, using the descriptor instead of path.
    internal FileStream OpenRead(string path)
    {
        using var entry = Open(path);
        if (SafeFileMetadata.LinuxAttributes(entry) != FileAttributes.Normal)
            throw new IOException("Safe mode requires a regular file.");
        return File.OpenRead(Descriptor(entry));
    }

    internal IEnumerable<string> Entries(string path)
    {
        using var directory = Open(path);
        foreach (string entry in Directory.EnumerateFileSystemEntries(Descriptor(directory)))
            yield return Path.Combine(path, Path.GetFileName(entry));
    }

    internal bool MakeDirectory(string path)
    {
        using var directory = Open(Path.GetDirectoryName(path)!);
        return MkdirAt(directory, Path.GetFileName(path), 0x1ff) == 0; // 0777, filtered by umask
    }

    internal void Write(string path, byte[] bytes)
    {
        using var directory = Open(Path.GetDirectoryName(path)!);
        string temporary = $".arcticc-{Guid.NewGuid():N}.tmp";
        string candidate = Path.Combine(Descriptor(directory), temporary);
        bool staged = false;
        try
        {
            using (var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (RenameAt(directory, temporary, directory, Path.GetFileName(path)) != 0)
                throw Error(path);
            staged = false;
        }
        finally
        {
            if (staged) UnlinkAt(directory, temporary, 0);
        }
    }

    private static string Descriptor(SafeFileHandle handle) => $"/proc/self/fd/{handle.DangerousGetHandle()}";

    private static IOException Error(string path)
    {
        int code = Marshal.GetLastPInvokeError();
        return code switch
        {
            2 => new FileNotFoundException($"File not found: '{path}'.", path),
            20 => new DirectoryNotFoundException($"Directory not found for '{path}'."),
            18 or 40 => new IOException("Safe mode blocks links and nested mounts."),
            _ => new IOException($"Safe mode cannot access '{path}' (Linux error {code}).")
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenHow { internal ulong Flags, Mode, Resolve; }

    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long OpenAt2(long number, int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref OpenHow how, nuint size);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern long OpenAt2(long number, SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref OpenHow how, nuint size);
    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    private static extern int MkdirAt(SafeFileHandle directory, string name, uint mode);
    [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
    private static extern int RenameAt(SafeFileHandle source, string name, SafeFileHandle destination, string target);
    [DllImport("libc", EntryPoint = "unlinkat")]
    private static extern int UnlinkAt(SafeFileHandle directory, string name, int flags);
}
