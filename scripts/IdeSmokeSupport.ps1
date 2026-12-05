# Shared, process-scoped WinForms automation for IDE smoke tests.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
if (-not ('ArcticCIdeSmokeSupport.WindowMessages' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcticCIdeSmokeSupport
{
    public static class WindowMessages
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDlgItem(IntPtr window, int controlId);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr window, NativePoint point, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { internal int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
        private static extern IntPtr Send(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendText(IntPtr window, uint message, IntPtr wParam, string lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr ReadText(IntPtr window, uint message, IntPtr wParam, StringBuilder lParam,
            uint flags, uint timeout, out IntPtr result);

        private const uint AbortIfHung = 2;
        private const uint Timeout = 3000;

        private static IntPtr CheckWindow(int processId, long handle)
        {
            var window = new IntPtr(handle);
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != processId)
                throw new InvalidOperationException("The window does not belong to the smoke IDE process.");
            return window;
        }

        private static void Check(bool success)
        {
            if (!success)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static string Read(int processId, long handle)
        {
            IntPtr window = CheckWindow(processId, handle);
            IntPtr result;
            Check(Send(window, 0x000E, IntPtr.Zero, IntPtr.Zero, AbortIfHung, Timeout, out result) != IntPtr.Zero); // WM_GETTEXTLENGTH
            int length = result.ToInt32();
            if (length < 0 || length > 1024 * 1024)
                throw new InvalidOperationException("The editor or output exceeded the smoke text limit.");
            var text = new StringBuilder(length + 1);
            Check(ReadText(window, 0x000D, (IntPtr)text.Capacity, text, AbortIfHung, Timeout, out result) != IntPtr.Zero); // WM_GETTEXT
            return text.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        }

        public static void SetEdit(int processId, long handle, string text)
        {
            IntPtr result;
            Check(SendText(CheckWindow(processId, handle), 0x000C, IntPtr.Zero, text,
                AbortIfHung, Timeout, out result) != IntPtr.Zero); // WM_SETTEXT
        }

        public static void ReplaceEditor(int processId, long handle, string text)
        {
            IntPtr window = CheckWindow(processId, handle);
            IntPtr result;
            Check(Send(window, 0x00B1, IntPtr.Zero, (IntPtr)(-1), AbortIfHung, Timeout, out result) != IntPtr.Zero); // EM_SETSEL
            Check(SendText(window, 0x00C2, (IntPtr)1, text, AbortIfHung, Timeout, out result) != IntPtr.Zero); // EM_REPLACESEL
        }

        public static void Select(int processId, long handle, int start, int end)
        {
            IntPtr result;
            Check(Send(CheckWindow(processId, handle), 0x00B1, (IntPtr)start, (IntPtr)end,
                AbortIfHung, Timeout, out result) != IntPtr.Zero); // EM_SETSEL
        }

        public static int[] Selection(int processId, long handle)
        {
            IntPtr result;
            Check(Send(CheckWindow(processId, handle), 0x00B0, IntPtr.Zero, IntPtr.Zero,
                AbortIfHung, Timeout, out result) != IntPtr.Zero); // EM_GETSEL
            int packed = unchecked((int)result.ToInt64());
            if (packed == -1)
                throw new InvalidOperationException("The selection was too large for this smoke fixture.");
            return new[] { packed & 0xFFFF, (packed >> 16) & 0xFFFF };
        }

        public static void PressKey(int processId, long handle, int key, int scanCode)
        {
            Check(PostMessage(CheckWindow(processId, handle), 0x0100, (IntPtr)key, (IntPtr)(1 | (scanCode << 16)))); // WM_KEYDOWN
        }

        public static void Click(int processId, long handle)
        {
            Check(PostMessage(CheckWindow(processId, handle), 0x00F5, IntPtr.Zero, IntPtr.Zero)); // BM_CLICK
        }

        public static void ClickPreview(int processId, long handle)
        {
            IntPtr target = CheckWindow(processId, handle);
            var point = (IntPtr)0x000A000A; // Client position (10, 10) within the fixture button.
            Check(PostMessage(target, 0x0201, (IntPtr)1, point)); // WM_LBUTTONDOWN, MK_LBUTTON
            Check(PostMessage(target, 0x0202, IntPtr.Zero, point)); // WM_LBUTTONUP
        }

        public static void DragPreview(int processId, long handle, int startX, int startY, int endX, int endY)
        {
            IntPtr target = CheckWindow(processId, handle);
            var start = (IntPtr)((startX & 0xFFFF) | ((startY & 0xFFFF) << 16));
            var end = (IntPtr)((endX & 0xFFFF) | ((endY & 0xFFFF) << 16));
            Check(PostMessage(target, 0x0201, (IntPtr)1, start)); // WM_LBUTTONDOWN
            Check(PostMessage(target, 0x0200, (IntPtr)1, end)); // WM_MOUSEMOVE
            Check(PostMessage(target, 0x0202, IntPtr.Zero, end)); // WM_LBUTTONUP
        }

        public static long[] PreviewChildAt(int processId, long canvas, int x, int y)
        {
            IntPtr parent = CheckWindow(processId, canvas);
            IntPtr child = ChildWindowFromPointEx(parent, new NativePoint { X = x, Y = y }, 1); // CWP_SKIPINVISIBLE
            if (child == IntPtr.Zero || child == parent)
                return Array.Empty<long>();
            NativeRect rectangle;
            Check(GetWindowRect(CheckWindow(processId, child.ToInt64()), out rectangle));
            return new long[] { child.ToInt64(), rectangle.Left, rectangle.Top, rectangle.Right - rectangle.Left, rectangle.Bottom - rectangle.Top };
        }

        public static void Close(int processId, long handle)
        {
            Check(PostMessage(CheckWindow(processId, handle), 0x0112, (IntPtr)0xF060, IntPtr.Zero)); // WM_SYSCOMMAND, SC_CLOSE
        }

        public static void ClickNativeDialogButton(int processId, long dialogHandle, int controlId)
        {
            IntPtr dialog = CheckWindow(processId, dialogHandle);
            IntPtr button = GetDlgItem(dialog, controlId);
            if (button == IntPtr.Zero)
                throw new InvalidOperationException("The expected native dialog button is missing.");
            Check(PostMessage(dialog, 0x0111, (IntPtr)controlId, CheckWindow(processId, button.ToInt64()))); // WM_COMMAND, BN_CLICKED
        }
    }
}
'@
}

$automation = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]
$controlType = [System.Windows.Automation.ControlType]
$native = [ArcticCIdeSmokeSupport.WindowMessages]
$root = $automation::RootElement
$utf8 = [System.Text.UTF8Encoding]::new($false)
function Find-Window($Process, [string] $Caption) {
    $owner = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Caption),
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::Window))
    foreach ($window in $root.FindAll($scope::Children, $owner)) {
        if ($window.Current.Name -ceq $Caption) { return $window }
        $owned = $window.FindFirst($scope::Descendants, $condition)
        if ($null -ne $owned) { return $owned }
    }
    return $null
}

function Wait-For([string] $Description, [scriptblock] $Probe) {
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    while ($deadline.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        try {
            $value = & $Probe
            if ($value) { return $value }
        } catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 80
    }
    throw "Timed out waiting for $Description."
}

function Find-Control($Window, [string] $Name, $Type) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $Type))
    return $Window.FindFirst($scope::Descendants, $condition)
}

function Find-TextControl($Process, $Window, [string] $Text) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::Document)
    foreach ($element in $Window.FindAll($scope::Descendants, $condition)) {
        $handle = $element.Current.NativeWindowHandle
        if ($handle -eq 0 -or $element.Current.IsOffscreen) { continue }
        if ($native::Read($Process.Id, $handle).Contains($Text)) { return $element }
    }
    return $null
}

function Find-EditorWindow($Process, [string] $FileName, [switch] $Dirty) {
    $Process.Refresh()
    $handle = $Process.MainWindowHandle
    if ($handle -eq [IntPtr]::Zero) { return $null }
    $window = $automation::FromHandle($handle)
    $suffix = ' ' + $FileName
    if ($Dirty) { $suffix += ' *' }
    if ($window.Current.Name.EndsWith($suffix, [StringComparison]::Ordinal)) { return $window }
    return $null
}

function Invoke-Button($Process, $Window, [string] $Name) {
    $button = Wait-For "the enabled '$Name' button" {
        $element = Find-Control $Window $Name ($controlType::Button)
        if ($null -ne $element -and $element.Current.IsEnabled -and $element.Current.NativeWindowHandle -ne 0) { $element }
    }
    $native::Click($Process.Id, $button.Current.NativeWindowHandle)
}

function Find-FilenameField($Dialog) {
    $standardId = [System.Windows.Automation.PropertyCondition]::new($automation::AutomationIdProperty, '1001')
    $multiSelectId = [System.Windows.Automation.PropertyCondition]::new($automation::AutomationIdProperty, '1148')
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.OrCondition]::new($standardId, $multiSelectId),
        [System.Windows.Automation.PropertyCondition]::new($automation::ClassNameProperty, 'Edit'))
    return Wait-For 'the native file picker filename field' { $Dialog.FindFirst($scope::Descendants, $condition) }
}

function Open-PickerPath($Process, [string] $Caption, [string] $Path) {
    $dialog = Wait-For "the '$Caption' file picker" { Find-Window $Process $Caption }
    $field = Find-FilenameField $dialog
    $native::SetEdit($Process.Id, $field.Current.NativeWindowHandle, $Path)
    $native::ClickNativeDialogButton($Process.Id, $dialog.Current.NativeWindowHandle, 1) # IDOK
    Wait-For "the '$Caption' file picker to close" { $null -eq (Find-Window $Process $Caption) } | Out-Null
}

function Open-File($Process, $Window, [string] $Path) {
    Invoke-Button $Process $Window 'Odpri datoteko'
    Open-PickerPath $Process 'Odpri datoteke ArcticC' $Path
}

function Wait-ForButtonState($Window, [string] $Name, [bool] $Enabled) {
    Wait-For "'$Name' enabled=$Enabled" {
        $button = Find-Control $Window $Name ($controlType::Button)
        $null -ne $button -and $button.Current.IsEnabled -eq $Enabled
    } | Out-Null
}

function Start-Editor([string] $Exe, [string] $ProjectRoot, [string] $StateRoot, [string] $Toolchain) {
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $ProjectRoot
    $info.Arguments = '"' + $ProjectRoot + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $StateRoot
    if ($Toolchain) {
        $info.EnvironmentVariables['PATH'] = $Toolchain + ';' + $info.EnvironmentVariables['PATH']
        $info.EnvironmentVariables['ARCTICC_GDB'] = Join-Path $Toolchain 'gdb.exe'
    }
    return [Diagnostics.Process]::Start($info)
}
