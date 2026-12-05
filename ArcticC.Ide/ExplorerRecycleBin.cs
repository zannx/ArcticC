using System.Runtime.InteropServices;

namespace ArcticC.Ide;

internal static class ExplorerRecycleBin
{
    private static readonly Guid RecycleBinFolder = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid TransferHandler = new("D5E346A1-F753-4932-B403-4574800E2498");
    private static readonly Guid ShellItemInterface = typeof(IShellItem).GUID;
    private static readonly Guid TransferSourceInterface = typeof(ITransferSource).GUID;

    internal static void Move(string path, bool isFolder)
    {
        string fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        FileAttributes attributes = File.GetAttributes(fullPath);
        if (Path.GetDirectoryName(fullPath) is null || attributes.HasFlag(FileAttributes.ReparsePoint) ||
            attributes.HasFlag(FileAttributes.Directory) != isFolder)
            throw new IOException("Izbranega elementa ni mogoče premakniti v koš.");

        IShellItem? source = null;
        IShellItem? parent = null;
        IShellItem? recycleBin = null;
        ITransferSource? transfer = null;
        IShellItem? movedItem = null;
        try
        {
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(fullPath, 0, in ShellItemInterface, out source));
            source.GetParent(out parent);
            parent.BindToHandler(0, in TransferHandler, in TransferSourceInterface, out transfer);
            Marshal.ThrowExceptionForHR(SHGetKnownFolderItem(in RecycleBinFolder, 0, 0, in ShellItemInterface, out recycleBin));
            // The recycle-only operation has no permanent-delete fallback.
            int result = transfer.RecycleItem(source, recycleBin, 0, out movedItem);
            // The Shell can return a positive success code without supplying a new Shell item.
            if (result < 0 || Path.Exists(fullPath))
                throw new IOException("Windows elementa ni mogel premakniti v koš.", Marshal.GetExceptionForHR(result));
        }
        catch (COMException exception)
        {
            throw new IOException("Windows elementa ni mogel premakniti v koš.", exception);
        }
        finally
        {
            Release(movedItem);
            Release(transfer);
            Release(recycleBin);
            Release(parent);
            Release(source);
        }
    }

    private static void Release(object? item)
    {
        if (item is not null)
            Marshal.ReleaseComObject(item);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, in Guid interfaceId,
        out IShellItem item);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderItem(in Guid folderId, uint flags, nint token, in Guid interfaceId,
        out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint bindContext, in Guid handlerId, in Guid interfaceId, out ITransferSource transfer);
        void GetParent(out IShellItem parent);
    }

    [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITransferSource
    {
        // Keep the preceding methods in their Windows SDK vtable order.
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetProperties(nint properties);
        void OpenItem(IShellItem item, uint flags, in Guid interfaceId, out nint resource);
        void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags,
            out IShellItem movedItem);

        [PreserveSig]
        int RecycleItem(IShellItem item, IShellItem destination, uint flags, out IShellItem? recycledItem);
    }
}
