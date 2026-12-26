using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using static ArcticC.Tooling.DesktopNative;

namespace ArcticC.Tooling;

// Native controls keep keyboard navigation, selection and editing in Windows.
// No WinForms runtime, browser, local server or dynamically loaded plug-in.
internal sealed class DesktopWindow : IDisposable
{
    private readonly DesktopSession session;
    private readonly string className = "ArcticC." + Guid.NewGuid().ToString("N");
    private readonly WindowProc callback;
    private readonly nint instance = GetModuleHandleW(null);
    private readonly List<(nint Handle, int Top, int Height)> rows = [];
    private readonly Dictionary<string, nint> controls = new(StringComparer.Ordinal);
    private readonly nint font;
    private bool arranging;
    private int contentHeight, offset;
    private string? pending;
    private bool closed;
    internal nint Handle { get; private set; }
    internal nint Control(string id) => controls[id];

    internal DesktopWindow(DesktopSession session)
    {
        this.session = session;
        callback = OnMessage;
        var wc = new WindowClass
        {
            Name = className, Proc = Marshal.GetFunctionPointerForDelegate(callback),
            Instance = instance, Cursor = LoadCursorW(0, 32512), Background = 16 // COLOR_BTNFACE + 1
        };
        if (RegisterClassW(ref wc) == 0) throw new Win32Exception();
        try
        {
            Handle = CreateWindowExW(0, className, "", WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN | WS_VSCROLL,
                int.MinValue, 0, 520, Math.Min(630, GetSystemMetrics(17)), 0, 0, instance, 0);
            if (Handle == 0) throw new Win32Exception();
            font = CreateFontW(-17, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
            if (font == 0) throw new Win32Exception();
            Render();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Handle == 0 && closed) return;
        closed = true;
        if (Handle != 0) DestroyWindow(Handle);
        Handle = 0;
        if (font != 0) DeleteObject(font);
        UnregisterClassW(className, instance);
        GC.KeepAlive(callback);
    }

    internal void Show()
    {
        ShowWindow(Handle, 5);
        FocusFirst();
        while (!closed)
        {
            int result = GetMessageW(out var msg, 0, 0, 0);
            if (result < 0) throw new Win32Exception();
            if (result == 0) break;
            if (msg.Id == WM_KEYDOWN && msg.WParam == 27) break;
            if (msg.Id == WM_KEYDOWN && msg.WParam == 13 && session.View is { } view)
            {
                var buttons = view.Controls.Where(c => c.Kind == "button" && c.Enabled);
                pending = (buttons.FirstOrDefault(b => controls[b.Id] == msg.Window) ?? buttons.FirstOrDefault())?.Id;
            }
            else if (!IsDialogMessageW(Handle, ref msg))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            ProcessPending();
        }
    }

    // Never call the interpreter, destroy controls or propagate an exception
    // across a Windows callback. Return to the managed message loop first.
    private nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_CLOSE:
                closed = true;
                // A synchronous close may arrive while GetMessage is waiting.
                PostMessageW(hwnd, 0, 0, 0);
                return 0;
            case WM_COMMAND when lParam != 0 && !arranging:
                int notification = (int)(wParam >> 16) & 0xFFFF;
                if (notification == 0 && session.View is { } view)
                {
                    foreach (var c in view.Controls)
                        if (c.Kind == "button" && c.Enabled && controls.GetValueOrDefault(c.Id) == lParam)
                            pending = c.Id;
                }
                // EN_SETFOCUS, BN_SETFOCUS, LBN_SETFOCUS.
                if (notification is 256 or 6 or 4)
                {
                    var row = rows.Find(r => r.Handle == lParam);
                    GetClientRect(hwnd, out var rect);
                    if (row.Top < offset) Arrange(row.Top - 8);
                    else if (row.Top + row.Height > offset + rect.Bottom)
                        Arrange(row.Top + row.Height + 8 - rect.Bottom);
                }
                return 0;
            case WM_SIZE when Handle != 0:
                Arrange(offset);
                return 0;
            case WM_MOUSEWHEEL:
                Arrange(offset - (short)(wParam >> 16) * 48 / 120);
                return 0;
            case WM_VSCROLL when lParam == 0:
                GetClientRect(hwnd, out var page);
                Arrange((wParam & 0xFFFF) switch
                {
                    0 => offset - 30, 1 => offset + 30,
                    2 => offset - page.Bottom, 3 => offset + page.Bottom,
                    4 or 5 => (int)(wParam >> 16) & 0xFFFF,
                    6 => 0, 7 => contentHeight, _ => offset
                });
                return 0;
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    internal void ProcessPending()
    {
        if (closed || pending is not { } action || session.View is not { } frame) return;
        pending = null;
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in frame.Controls)
        {
            if (c.Kind is "label" or "button") continue;
            nint handle = controls[c.Id];
            if (c.Kind == "input")
            {
                var text = new StringBuilder(DesktopView.TextLimit + 1);
                GetWindowTextW(handle, text, text.Capacity);
                fields[c.Id] = text.ToString();
            }
            else if (c.Kind == "checkbox")
                fields[c.Id] = SendMessageW(handle, BM_GETCHECK, 0, 0) == 1 ? "true" : "false";
            else
                fields[c.Id] = ((int)SendMessageW(handle, LB_GETCURSEL, 0, 0)).ToString(CultureInfo.InvariantCulture);
        }
        session.Click(action, fields);
        if (session.View is null) closed = true;
        else
        {
            Render();
            if (IsWindowVisible(Handle)) FocusFirst();
        }
    }

    private void FocusFirst()
    {
        foreach (var c in session.View!.Controls)
            if (c.Kind != "label" && c.Enabled)
            {
                SetFocus(controls[c.Id]);
                break;
            }
    }

    private void Render()
    {
        var view = session.View!;
        SetWindowTextW(Handle, view.Title);
        arranging = true;
        foreach (var row in rows) DestroyWindow(row.Handle);
        rows.Clear();
        controls.Clear();
        contentHeight = 18;
        foreach (var c in view.Controls)
        {
            if (c.Kind is "input" or "listbox")
                Add("STATIC", c.Text, SS_NOPREFIX, 23, gap: 2);
            nint handle;
            switch (c.Kind)
            {
                case "label":
                    Add("STATIC", c.Text, SS_NOPREFIX, 40);
                    continue;
                case "input":
                    handle = Add("EDIT", c.Value, WS_TABSTOP | ES_AUTOHSCROLL, 30, border: true);
                    SendMessageW(handle, EM_SETLIMITTEXT, c.Limit, 0);
                    break;
                case "checkbox":
                    handle = Add("BUTTON", Escape(c.Text), WS_TABSTOP | BS_NOTIFY | BS_AUTOCHECKBOX, 26);
                    SendMessageW(handle, BM_SETCHECK, c.Value == "true" ? 1 : 0, 0);
                    break;
                case "listbox":
                    handle = Add("LISTBOX", "", WS_TABSTOP | WS_VSCROLL | LBS_NOINTEGRALHEIGHT | LBS_NOTIFY, 126, border: true);
                    foreach (string item in c.Items)
                        if (SendText(handle, LB_ADDSTRING, 0, item) < 0) throw new Win32Exception("Could not add a list item.");
                    SendMessageW(handle, LB_SETCURSEL, int.Parse(c.Value, CultureInfo.InvariantCulture), 0);
                    break;
                default:
                    handle = Add("BUTTON", Escape(c.Text), WS_TABSTOP | BS_NOTIFY, 36);
                    if (!c.Enabled) EnableWindow(handle, false);
                    break;
            }
            controls.Add(c.Id, handle);
        }
        arranging = false;
        Arrange(offset);
        InvalidateRect(Handle, 0, true);
    }

    private static string Escape(string text) => text.Replace("&", "&&", StringComparison.Ordinal);

    private nint Add(string kind, string text, uint style, int height, int gap = 12, bool border = false)
    {
        nint child = CreateWindowExW(border ? WS_EX_CLIENTEDGE : 0, kind, text, WS_CHILD | WS_VISIBLE | style,
            0, 0, 0, 0, Handle, rows.Count + 100, instance, 0);
        if (child == 0) throw new Win32Exception();
        SendMessageW(child, WM_SETFONT, font, 0);
        rows.Add((child, contentHeight, height));
        contentHeight += height + gap;
        return child;
    }

    private void Arrange(int desired)
    {
        if (arranging || Handle == 0) return;
        arranging = true;
        GetClientRect(Handle, out var rect);
        offset = Math.Clamp(desired, 0, Math.Max(0, contentHeight - rect.Bottom));
        var scroll = new ScrollInfo
        {
            Size = Marshal.SizeOf<ScrollInfo>(), Mask = 7, Maximum = contentHeight - 1,
            Page = rect.Bottom, Position = offset
        };
        SetScrollInfo(Handle, 1, ref scroll, true);
        GetClientRect(Handle, out rect);
        foreach (var row in rows)
            MoveWindow(row.Handle, 20, row.Top - offset, Math.Max(1, rect.Right - 40), row.Height, true);
        arranging = false;
    }
}
