#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
    & $windowsPowerShell -NoProfile -STA -File $PSCommandPath -IdePath $exe -TimeoutSeconds $TimeoutSeconds
    exit $LASTEXITCODE
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcticCIdeSmoke
{
    public static class WindowMessages
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDlgItem(IntPtr window, int controlId);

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
        private const uint MessageTimeout = 3000;

        private static IntPtr CheckWindow(int processId, long handle)
        {
            var window = new IntPtr(handle);
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != processId)
                throw new InvalidOperationException("The target window does not belong to the smoke IDE process.");
            return window;
        }

        private static void CheckResult(IntPtr result)
        {
            if (result == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static string ReadEditor(int processId, long handle)
        {
            IntPtr window = CheckWindow(processId, handle);
            IntPtr result;
            CheckResult(Send(window, 0x000E, IntPtr.Zero, IntPtr.Zero, AbortIfHung, MessageTimeout, out result)); // WM_GETTEXTLENGTH
            int length = result.ToInt32();
            if (length < 0 || length > 1024 * 1024)
                throw new InvalidOperationException("The editor text length is out of bounds.");
            var text = new StringBuilder(length + 1);
            CheckResult(ReadText(window, 0x000D, (IntPtr)text.Capacity, text, AbortIfHung, MessageTimeout, out result)); // WM_GETTEXT
            return text.ToString();
        }

        public static void ReplaceEditor(int processId, long handle, string text)
        {
            IntPtr window = CheckWindow(processId, handle);
            IntPtr result;
            CheckResult(Send(window, 0x00B1, IntPtr.Zero, (IntPtr)(-1), AbortIfHung, MessageTimeout, out result)); // EM_SETSEL
            CheckResult(SendText(window, 0x00C2, (IntPtr)1, text, AbortIfHung, MessageTimeout, out result)); // EM_REPLACESEL
        }

        public static void SetNativeEdit(int processId, long handle, string text)
        {
            IntPtr result;
            CheckResult(SendText(CheckWindow(processId, handle), 0x000C, IntPtr.Zero, text,
                AbortIfHung, MessageTimeout, out result)); // WM_SETTEXT
        }

        public static void Click(int processId, long handle)
        {
            if (!PostMessage(CheckWindow(processId, handle), 0x00F5, IntPtr.Zero, IntPtr.Zero)) // BM_CLICK
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static void Close(int processId, long handle)
        {
            if (!PostMessage(CheckWindow(processId, handle), 0x0112, (IntPtr)0xF060, IntPtr.Zero)) // WM_SYSCOMMAND, SC_CLOSE
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static void ClickNativeDialogButton(int processId, long dialogHandle, int controlId)
        {
            IntPtr dialog = CheckWindow(processId, dialogHandle);
            IntPtr button = GetDlgItem(dialog, controlId);
            if (button == IntPtr.Zero)
                throw new InvalidOperationException("The expected native dialog button is missing.");
            if (!PostMessage(dialog, 0x0111, (IntPtr)controlId, CheckWindow(processId, button.ToInt64()))) // WM_COMMAND, BN_CLICKED
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
'@

$automation = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]
$utf8 = [System.Text.UTF8Encoding]::new($false)
$root = [System.Windows.Automation.AutomationElement]::RootElement

function Find-Window($Process, [string] $Caption) {
    $owner = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Caption),
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window))
    foreach ($window in $root.FindAll($scope::Children, $owner)) {
        if ($window.Current.Name -ceq $Caption) { return $window }
        # WinForms owned modals are often shown under the editor in the UI Automation tree.
        $dialog = $window.FindFirst($scope::Descendants, $condition)
        if ($null -ne $dialog) { return $dialog }
    }
    return $null
}

function Wait-For([string] $Description, [scriptblock] $Probe) {
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    while ($deadline.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        try {
            $value = & $Probe
            if ($value) { return $value }
        } catch [System.Windows.Automation.ElementNotAvailableException] {
            # A change in the tab or dialog can invalidate an automation element between queries.
        }
        Start-Sleep -Milliseconds 80
    }
    throw "Timed out waiting for $Description."
}

function Find-Editor($Process, [string] $Text) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
    $documentControl = [System.Windows.Automation.PropertyCondition]::new(
        $automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document)
    foreach ($window in $root.FindAll($scope::Children, $condition)) {
        foreach ($editor in $window.FindAll($scope::Descendants, $documentControl)) {
            if ($editor.Current.IsOffscreen -or $editor.Current.NativeWindowHandle -eq 0) { continue }
            $handle = $editor.Current.NativeWindowHandle
            $contents = [ArcticCIdeSmoke.WindowMessages]::ReadEditor($Process.Id, $handle)
            if ($contents.Contains($Text)) { return @{ Window = $window; Handle = $handle } }
        }
    }
    return $null
}

function Invoke-Button($Process, $Window, [string] $Name) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))
    $button = Wait-For "button '$Name'" {
        $candidate = $Window.FindFirst($scope::Descendants, $condition)
        if ($null -ne $candidate -and $candidate.Current.IsEnabled -and $candidate.Current.NativeWindowHandle -ne 0) {
            $candidate
        }
    }
    [ArcticCIdeSmoke.WindowMessages]::Click($Process.Id, $button.Current.NativeWindowHandle)
}

function Start-Editor([string] $Exe, [string] $ProjectRoot, [string] $StateRoot) {
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $ProjectRoot
    $info.Arguments = '"' + $ProjectRoot + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $StateRoot
    return [Diagnostics.Process]::Start($info)
}

function Assert-DiskText([string] $Path, [string] $Expected, [string] $Stage) {
    $comparer = [Collections.StructuralComparisons]::StructuralEqualityComparer
    if (!$comparer.Equals([IO.File]::ReadAllBytes($Path), $utf8.GetBytes($Expected))) {
        throw "The disk file changed unexpectedly $Stage."
    }
}

function Find-RecoverySnapshot([string] $Snapshots, [string] $Path, [string] $Marker) {
    if (!(Test-Path -LiteralPath $Snapshots)) { return $null }
    return Get-ChildItem -LiteralPath $Snapshots -Recurse -File -Filter '*.json' |
        Where-Object {
            try {
                $snapshot = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($_.FullName))
                $snapshot.FilePath -ieq $Path -and $snapshot.Text.Contains($Marker)
            }
            catch [IO.IOException] { $false }
        } | Select-Object -First 1
}

function Open-SaveConflict($Process, $Window) {
    Invoke-Button $Process $Window 'Shrani datoteko'
    return Wait-For 'the on-disk conflict dialog' { Find-Window $Process 'Datoteka se je spremenila na disku' }
}

function Submit-CopyName($Process, [string] $Path) {
    $dialog = Wait-For 'the save-copy dialog' { Find-Window $Process 'Shrani kopijo' }
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::AutomationIdProperty, '1001'),
        [System.Windows.Automation.PropertyCondition]::new($automation::ClassNameProperty, 'Edit'))
    $edit = Wait-For 'the save-copy filename field' { $dialog.FindFirst($scope::Descendants, $condition) }
    $fileNameHandle = $edit.Current.NativeWindowHandle
    $suggestion = [ArcticCIdeSmoke.WindowMessages]::ReadEditor($Process.Id, $fileNameHandle)
    if ($suggestion -cne [IO.Path]::GetFileName($Path) -and $suggestion -cne [IO.Path]::GetFileNameWithoutExtension($Path)) {
        throw 'The IDE did not suggest the expected copy filename.'
    }
    # Pin the scratch path even if the native dialog remembers a previous folder.
    [ArcticCIdeSmoke.WindowMessages]::SetNativeEdit($Process.Id, $fileNameHandle, $Path)
    [ArcticCIdeSmoke.WindowMessages]::ClickNativeDialogButton($Process.Id, $dialog.Current.NativeWindowHandle, 1) # IDOK
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-recovery-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'project'
$state = Join-Path $scratch 'state'
$source = Join-Path $project 'main.arcticc'
$original = 'print("SMOKE_ORIGINAL");' + "`n"
$draft = 'print("SMOKE_DRAFT_8F6A0D");' + "`n"
$external = 'print("SMOKE_EXTERNAL");' + "`r`n"
$draftMarker = 'SMOKE_DRAFT_8F6A0D'
$process = $null
$passed = $false

try {
    [IO.Directory]::CreateDirectory($project) | Out-Null
    [IO.Directory]::CreateDirectory($state) | Out-Null
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"dependencies":{}}', $utf8)
    [IO.File]::WriteAllText($source, $original, $utf8)

    $process = Start-Editor $exe $project $state
    $editor = Wait-For 'the original source in ArcticC IDE' { Find-Editor $process 'SMOKE_ORIGINAL' }
    [ArcticCIdeSmoke.WindowMessages]::ReplaceEditor($process.Id, $editor.Handle, $draft)
    Wait-For 'the unsaved draft in the editor' { Find-Editor $process $draftMarker } | Out-Null
    $snapshots = Join-Path $state 'ArcticC\ide-recovery'
    Wait-For 'the committed recovery snapshot' { Find-RecoverySnapshot $snapshots $source $draftMarker } | Out-Null
    Assert-DiskText $source $original 'before the simulated crash'
    $process.Kill()
    if (!$process.WaitForExit(5000)) { throw 'The first smoke IDE process did not stop.' }
    $process.Dispose()
    $process = $null

    $process = Start-Editor $exe $project $state
    $recovery = Wait-For 'the recovery prompt' { Find-Window $process 'Obnovitev dela' }
    Invoke-Button $process $recovery 'Obnovi'
    $restored = Wait-For 'the restored draft in the editor' { Find-Editor $process $draftMarker }
    Assert-DiskText $source $original 'after restoring the draft'
    Write-Output 'PASS Unsaved text survived a forced exit and was restored without changing the saved file.'

    [ArcticCIdeSmoke.WindowMessages]::Close($process.Id, $restored.Window.Current.NativeWindowHandle)
    $confirm = Wait-For 'the dirty-document close prompt' { Find-Window $process 'ArcticC IDE' }
    [ArcticCIdeSmoke.WindowMessages]::ClickNativeDialogButton($process.Id, $confirm.Current.NativeWindowHandle, 2) # IDCANCEL
    Wait-For 'the close prompt to dismiss' { $null -eq (Find-Window $process 'ArcticC IDE') } | Out-Null
    $restored = Wait-For 'the draft after cancelling close' { Find-Editor $process $draftMarker }

    [IO.File]::WriteAllText($source, $external, $utf8)
    $conflictCaption = 'Datoteka se je spremenila na disku'
    $conflict = Open-SaveConflict $process $restored.Window
    Assert-DiskText $source $external 'while the conflict dialog was open'
    $keepEditing = 'Obdr' + [char]0x017E + 'i urejanje'
    Invoke-Button $process $conflict $keepEditing
    Wait-For 'the conflict dialog to dismiss' { $null -eq (Find-Window $process $conflictCaption) } | Out-Null
    $restored = Wait-For 'the draft after keeping the open edits' { Find-Editor $process $draftMarker }
    Assert-DiskText $source $external 'after keeping the open edits'
    Write-Output 'PASS Closing a restored dirty file prompted for confirmation, and cancelling a conflicting save preserved both versions.'

    $conflict = Open-SaveConflict $process $restored.Window
    Invoke-Button $process $conflict ('Znova nalo' + [char]0x017E + 'i')
    $reloaded = Wait-For 'the external text after reloading' { Find-Editor $process 'SMOKE_EXTERNAL' }
    Wait-For 'the reloaded draft snapshot to be cleared' { $null -eq (Find-RecoverySnapshot $snapshots $source $draftMarker) } | Out-Null
    Assert-DiskText $source $external 'after reloading'

    $copyMarker = 'SMOKE_COPY_DRAFT_6A0D'
    $copyText = 'print("' + $copyMarker + '");' + "`r`n"
    [ArcticCIdeSmoke.WindowMessages]::ReplaceEditor($process.Id, $reloaded.Handle, $copyText)
    Wait-For 'the committed copy draft snapshot' { Find-RecoverySnapshot $snapshots $source $copyMarker } | Out-Null
    $externalCopyCase = 'print("SMOKE_EXTERNAL_AFTER_RELOAD");' + "`n"
    [IO.File]::WriteAllText($source, $externalCopyCase, $utf8)
    $conflict = Open-SaveConflict $process $reloaded.Window
    Invoke-Button $process $conflict ('Shrani kopijo' + [char]0x2026)
    $copyPath = Join-Path $project 'main-kopija.arcticc'
    Submit-CopyName $process $copyPath
    Wait-For 'the saved copy' { Test-Path -LiteralPath $copyPath -PathType Leaf } | Out-Null
    $copyEditor = Wait-For 'the saved-copy tab' {
        $candidate = Find-Editor $process $copyMarker
        if ($candidate -and $candidate.Window.Current.Name.EndsWith('main-kopija.arcticc', [StringComparison]::Ordinal)) { $candidate }
    }
    Assert-DiskText $source $externalCopyCase 'after saving the copy'
    Assert-DiskText $copyPath $copyText 'in the saved copy with reloaded CRLF endings'
    [ArcticCIdeSmoke.WindowMessages]::Close($process.Id, $copyEditor.Window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The saved-copy IDE did not close normally.' }
    $process.Dispose()
    $process = $null
    if (Find-RecoverySnapshot $snapshots $source $copyMarker) { throw 'A completed save left behind its live recovery snapshot.' }
    Write-Output 'PASS Reload used the external file, Save Copy kept the separate draft with CRLF endings, and clean shutdown left no draft snapshot.'

    $process = Start-Editor $exe $project $state
    $fresh = Wait-For 'the changed source in a fresh IDE' { Find-Editor $process 'SMOKE_EXTERNAL_AFTER_RELOAD' }
    $oldBaselineMarker = 'SMOKE_BASELINE_DRAFT_DABA'
    $baselineDraft = 'print("' + $oldBaselineMarker + '");' + "`n"
    [ArcticCIdeSmoke.WindowMessages]::ReplaceEditor($process.Id, $fresh.Handle, $baselineDraft)
    Wait-For 'the original-baseline snapshot' { Find-RecoverySnapshot $snapshots $source $oldBaselineMarker } | Out-Null
    $process.Kill()
    if (!$process.WaitForExit(5000)) { throw 'The baseline smoke process did not stop.' }
    $process.Dispose()
    $process = $null

    $afterCrash = 'print("SMOKE_CHANGED_WHILE_CLOSED");' + "`n"
    [IO.File]::WriteAllText($source, $afterCrash, $utf8)
    $process = Start-Editor $exe $project $state
    $recovery = Wait-For 'recovery after an offline disk change' { Find-Window $process 'Obnovitev dela' }
    Invoke-Button $process $recovery 'Obnovi'
    $restored = Wait-For 'the pre-change draft' { Find-Editor $process $oldBaselineMarker }
    $conflict = Open-SaveConflict $process $restored.Window
    Assert-DiskText $source $afterCrash 'while saving a draft recovered after an offline disk change'
    Invoke-Button $process $conflict $keepEditing
    Wait-For 'the baseline conflict dialog to dismiss' { $null -eq (Find-Window $process $conflictCaption) } | Out-Null

    [ArcticCIdeSmoke.WindowMessages]::Close($process.Id, $restored.Window.Current.NativeWindowHandle)
    $confirm = Wait-For 'the final dirty-document close prompt' { Find-Window $process 'ArcticC IDE' }
    [ArcticCIdeSmoke.WindowMessages]::ClickNativeDialogButton($process.Id, $confirm.Current.NativeWindowHandle, 7) # IDNO
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The smoke IDE did not close normally.' }
    Assert-DiskText $source $afterCrash 'after closing the IDE'
    if (Find-RecoverySnapshot $snapshots $source $oldBaselineMarker) { throw 'Closing with discard left behind the current recovery snapshot.' }
    Write-Output 'PASS A disk change between IDE processes retained the pre-crash baseline and still raised a save conflict after recovery.'
    $passed = $true
} finally {
    if ($null -ne $process) {
        if (!$process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
        $process.Dispose()
    }
    if ($passed) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        $expectedParent = [IO.Path]::GetDirectoryName($scratch)
        $attributes = [IO.File]::GetAttributes($resolvedScratch)
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine $expectedParent -or
            ($attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The smoke workspace resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    } else {
        Write-Warning "Smoke fixtures kept at $scratch"
    }
}
