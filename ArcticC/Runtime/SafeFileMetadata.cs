using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ArcticC.Runtime;

// FileAttributes does not distinguish Unix FIFOs, sockets and devices from
// regular files, or report hard links. Check before opening a possible pipe.
// Only fields used by the policy are projected from the native structures.
internal static class SafeFileMetadata
{
    internal static FileAttributes LinuxAttributes(SafeFileHandle handle)
    {
        const int atEmptyPath = 0x1000, typeMask = 0xf000, regularFile = 0x8000, directory = 0x4000;
        const uint typeAndLinks = 0x1 | 0x4;
        int result = StatX((int)handle.DangerousGetHandle(), "", atEmptyPath, typeAndLinks, out var info);
        GC.KeepAlive(handle);
        if (result != 0 || (info.Mask & typeAndLinks) != typeAndLinks)
            throw new IOException("Safe mode cannot determine the file type.");
        if ((info.Mode & typeMask) == directory) return FileAttributes.Directory;
        if ((info.Mode & typeMask) == regularFile && info.LinkCount == 1) return FileAttributes.Normal;
        throw new IOException("Safe mode blocks links and special files.");
    }

    internal static bool IsRegularFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return GetFileInformationByHandle(handle, out var info) && info.LinkCount == 1;
            }

            const int typeMask = 0xf000, regularFile = 0x8000;
            if (OperatingSystem.IsLinux())
            {
                const int atCurrentDirectory = -100, atSymlinkNoFollow = 0x100;
                const uint typeAndLinks = 0x1 | 0x4;
                return StatX(atCurrentDirectory, path, atSymlinkNoFollow, typeAndLinks, out var info) == 0 &&
                    (info.Mask & typeAndLinks) == typeAndLinks && info.LinkCount == 1 &&
                    (info.Mode & typeMask) == regularFile;
            }
            if (OperatingSystem.IsMacOS())
            {
                int result = RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? LStatIntel(path, out var info) : LStat(path, out info);
                return result == 0 && info.LinkCount == 1 && (info.Mode & typeMask) == regularFile;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // An unsupported host cannot establish that the file is safe.
        }
        return false;
    }

    [StructLayout(LayoutKind.Explicit, Size = 52)]
    private struct WindowsFileInformation
    {
        [FieldOffset(40)] public uint LinkCount;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out WindowsFileInformation info);

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStatX
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint LinkCount;
        [FieldOffset(28)] public ushort Mode;
    }

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int StatX(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags, uint mask, out LinuxStatX info);

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(4)] public ushort Mode;
        [FieldOffset(6)] public ushort LinkCount;
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat")]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStat info);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat$INODE64")]
    private static extern int LStatIntel([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStat info);
}
