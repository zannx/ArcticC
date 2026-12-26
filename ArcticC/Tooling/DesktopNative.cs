using System.Runtime.InteropServices;
using System.Text;

namespace ArcticC.Tooling;

internal static class DesktopNative
{
    internal const uint WS_OVERLAPPEDWINDOW = 0x00CF0000, WS_VSCROLL = 0x00200000, WS_TABSTOP = 0x00010000,
        WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_EX_CLIENTEDGE = 0x200;
    internal const uint WM_CLOSE = 16, WM_SIZE = 5, WM_COMMAND = 273, WM_KEYDOWN = 256,
        WM_MOUSEWHEEL = 522, WM_VSCROLL = 277, WM_SETFONT = 48;
    internal const uint BS_AUTOCHECKBOX = 3, BS_NOTIFY = 0x4000, ES_AUTOHSCROLL = 128,
        LBS_NOINTEGRALHEIGHT = 256, LBS_NOTIFY = 1, SS_NOPREFIX = 128;
    internal const uint BM_GETCHECK = 240, BM_SETCHECK = 241, BM_CLICK = 245, EM_SETLIMITTEXT = 197,
        LB_ADDSTRING = 384, LB_GETCURSEL = 392, LB_SETCURSEL = 390;

    internal delegate nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WindowClass
    {
        public uint Style;
        public nint Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScrollInfo { public int Size, Mask, Minimum, Maximum, Page, Position, Track; }

    private const string User = "user32.dll";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern nint GetModuleHandleW(string? name);
    [DllImport(User, SetLastError = true)]
    internal static extern ushort RegisterClassW(ref WindowClass wc);
    [DllImport(User, CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern bool UnregisterClassW(string name, nint instance);
    [DllImport(User, SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y,
        int width, int height, nint parent, nint id, nint instance, nint param);
    [DllImport(User)] internal static extern bool DestroyWindow(nint hwnd);
    [DllImport(User)] internal static extern nint DefWindowProcW(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport(User)] internal static extern nint LoadCursorW(nint instance, nint id);
    [DllImport(User)] internal static extern int GetSystemMetrics(int index);
    [DllImport(User)] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport(User)] internal static extern bool ShowWindow(nint hwnd, int show);
    [DllImport(User)] internal static extern bool EnableWindow(nint hwnd, bool enabled);
    [DllImport(User)] internal static extern nint SetFocus(nint hwnd);
    [DllImport(User)] internal static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport(User)] internal static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport(User)] internal static extern int SetScrollInfo(nint hwnd, int bar, ref ScrollInfo info, bool redraw);
    [DllImport(User)] internal static extern bool MoveWindow(nint hwnd, int x, int y, int width, int height, bool repaint);
    [DllImport(User, SetLastError = true)] internal static extern int GetMessageW(out Message msg, nint hwnd, uint min, uint max);
    [DllImport(User)] internal static extern bool TranslateMessage(ref Message msg);
    [DllImport(User)] internal static extern nint DispatchMessageW(ref Message msg);
    [DllImport(User)] internal static extern bool IsDialogMessageW(nint hwnd, ref Message msg);
    [DllImport(User)] internal static extern nint SendMessageW(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport(User)] internal static extern bool PostMessageW(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport(User, CharSet = CharSet.Unicode, EntryPoint = "SendMessageW", ExactSpelling = true)]
    internal static extern nint SendText(nint hwnd, uint msg, nint wp, string text);
    [DllImport(User, CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport(User, CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int GetWindowTextW(nint hwnd, StringBuilder text, int length);
    [DllImport("gdi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight,
        uint italic, uint underline, uint strikeout, uint charset, uint precision, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(nint handle);
}
