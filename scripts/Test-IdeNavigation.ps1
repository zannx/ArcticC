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

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')

if (-not ('ArcticCIdeNavigationSmoke.KeyboardShortcut' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticCIdeNavigationSmoke
{
    public static class KeyboardShortcut
    {
        private const ushort Space = 0x20;
        private const ushort Control = 0xA2; // VK_LCONTROL

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint threadId, ref ThreadInfo info);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] inputs, int inputSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct ThreadInfo
        {
            internal uint Size, Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input { internal uint Type; internal InputData Data; }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] internal KeyInput Key;
            // Keep the native union size and alignment on both Windows architectures.
            [FieldOffset(0)] internal MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyInput
        {
            internal ushort Key, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }

        private static Input MakeKey(ushort key, bool up)
        {
            return new Input
            {
                Type = 1, // INPUT_KEYBOARD
                Data = new InputData { Key = new KeyInput { Key = key, Flags = up ? 2u : 0u } },
            };
        }

        public static bool TrySend(int processId, long editorHandle)
        {
            var editor = new IntPtr(editorHandle);
            uint editorOwner, foregroundOwner;
            uint editorThread = GetWindowThreadProcessId(editor, out editorOwner);
            IntPtr foreground = GetForegroundWindow();
            uint foregroundThread = GetWindowThreadProcessId(foreground, out foregroundOwner);
            if (editorThread == 0 || editorOwner != processId || foregroundOwner != processId || foregroundThread != editorThread)
                return false;

            var info = new ThreadInfo { Size = (uint)Marshal.SizeOf(typeof(ThreadInfo)) };
            if (!GetGUIThreadInfo(editorThread, ref info) || info.Focus != editor)
                return false;

            // Do not alter a modifier or Space the user is already holding.
            foreach (int key in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, Space })
                if ((GetAsyncKeyState(key) & 0x8000) != 0)
                    return false;

            var chord = new[] { MakeKey(Control, false), MakeKey(Space, false), MakeKey(Space, true), MakeKey(Control, true) };
            int size = Marshal.SizeOf(typeof(Input));
            if (GetForegroundWindow() != foreground || !GetGUIThreadInfo(editorThread, ref info) || info.Focus != editor)
                return false;
            uint sent = SendInput((uint)chord.Length, chord, size);
            if (sent == chord.Length)
                return true;

            int error = Marshal.GetLastWin32Error();
            if (sent != 0)
            {
                var releases = sent == 2 ? new[] { MakeKey(Space, true), MakeKey(Control, true) } : new[] { MakeKey(Control, true) };
                SendInput((uint)releases.Length, releases, size);
            }
            throw new Win32Exception(error, "Could not send Ctrl+Space to the focused smoke editor.");
        }
    }
}
'@
}

function Wait-ForSelectedText($Process, $Window, [string] $ExpectedSource, [string] $ExpectedSelection) {
    $start = $ExpectedSource.IndexOf($ExpectedSelection, [StringComparison]::Ordinal)
    if ($start -lt 0) { throw 'The selection must occur in the fixture source.' }
    Wait-For "the selection '$ExpectedSelection'" {
        $editor = Find-TextControl $Process $Window $ExpectedSource
        if ($null -ne $editor) {
            $range = $native::Selection($Process.Id, $editor.Current.NativeWindowHandle)
            $range[0] -eq $start -and $range[1] -eq ($start + $ExpectedSelection.Length)
        }
    } | Out-Null
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-navigation-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'nav project'
$obj = Join-Path $project 'obj'
$state = Join-Path $scratch 'state'
$mainPath = Join-Path $project 'main.arcticc'
$modulePath = Join-Path $project 'lib.arcticc'
$otherUsePath = Join-Path $project 'other-use.arcticc'
$nestedPath = Join-Path $project 'nested.arcticc'
$layoutPath = Join-Path $project 'layout.arcticui'
$moduleDisk = 'export func Stara() { return 1; }'
$searchText = 'SMOKE_ONLY_IN_OPEN_LIB'
$moduleOpen = 'export func Tocka(n) { return n + 4; } ' + [char]0x00B0 + ' ' + $searchText + ' ' + [char]0x00B0
$mainSource = 'import "./lib.arcticc" as lib; func Potrdi(value) { return value; } result = lib.Tocka(2);'
$otherUse = 'import "./lib.arcticc" as differentAlias; result = differentAlias.Tocka(5);'
$nestedSource = 'func Outer(input) { func Old(value) { return value + 1; } localSuggestion = Old(input); return localSuggestion; } result = Outer(4);'
$renamedSource = 'func Outer(input) { func NewStep(value) { return value + 1; } localSuggestion = NewStep(input); return localSuggestion; } result = Outer(4);'
$completionSource = $renamedSource.Replace('return localSuggestion;', 'return localSugWrong;')
$layoutSource = '<Window Title="Smoke"><Button Text="Testiraj dogodek" Click="Potrdi" Width="180" Height="42" /></Window>'
$process = $null
$passed = $false

try {
    foreach ($directory in @($obj, $state)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"dependencies":{}}', $utf8)
    [IO.File]::WriteAllText($mainPath, $mainSource, $utf8)
    [IO.File]::WriteAllText($modulePath, $moduleDisk, $utf8)
    [IO.File]::WriteAllText($otherUsePath, $otherUse, $utf8)
    [IO.File]::WriteAllText($nestedPath, $nestedSource, $utf8)
    [IO.File]::WriteAllText((Join-Path $project 'decoy.arcticc'), 'func Tocka(n) { return n; } result = Tocka(3);', $utf8)
    [IO.File]::WriteAllText((Join-Path $obj 'generated.arcticc'), ('print("' + $searchText + '");'), $utf8)
    $process = Start-Editor $exe $project $state ''
    $initial = Wait-For 'the initial editor window' {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { $automation::FromHandle($process.MainWindowHandle) }
    }
    Open-File $process $initial $modulePath
    $module = Wait-For 'lib.arcticc' { Find-EditorWindow $process 'lib.arcticc' }
    $editor = Wait-For 'the module in the editor' { Find-TextControl $process $module $moduleDisk }
    $native::ReplaceEditor($process.Id, $editor.Current.NativeWindowHandle, $moduleOpen)
    $module = Wait-For 'the unsaved module tab' { Find-EditorWindow $process 'lib.arcticc' -Dirty }
    Open-File $process $module $mainPath

    $main = Wait-For 'the main source tab' { Find-EditorWindow $process 'main.arcticc' }
    $editor = Wait-For 'the project entry editor' { Find-TextControl $process $main $mainSource }
    $caret = $mainSource.IndexOf('Tocka', [StringComparison]::Ordinal) + 2
    $handle = $editor.Current.NativeWindowHandle
    $native::Select($process.Id, $handle, $caret, $caret + 2)
    $native::PressKey($process.Id, $handle, 0x7B, 0x58) # VK_F12
    $module = Wait-For 'F12 navigation to the unsaved module' { Find-EditorWindow $process 'lib.arcticc' -Dirty }
    Wait-ForSelectedText $process $module $moduleOpen 'Tocka'
    if ([IO.File]::ReadAllText($modulePath) -cne $moduleDisk) { throw 'F12 changed the on-disk module.' }
    Write-Output 'PASS F12 found the exported symbol in the open unsaved module and selected its exact identifier.'

    Invoke-Button $process $module 'Paleta ukazov'
    $palette = Wait-For 'the command palette' { Find-Window $process 'Paleta ukazov' }
    $queryName = 'Poi' + [char]0x0161 + [char]0x010D + 'i ukaz ali bli' + [char]0x017E + 'njico'
    $paletteQuery = Wait-For 'the command palette search field' { Find-Control $palette $queryName ($controlType::Edit) }
    $backName = 'Nazaj na prej' + [char]0x0161 + 'nje mesto'
    $paletteHandle = $paletteQuery.Current.NativeWindowHandle
    $native::SetEdit($process.Id, $paletteHandle, $backName)
    $native::PressKey($process.Id, $paletteHandle, 0x0D, 0x1C) # VK_RETURN
    $main = Wait-For 'navigation back to main' { Find-EditorWindow $process 'main.arcticc' }
    Wait-ForSelectedText $process $main $mainSource 'ck'
    Write-Output 'PASS Go Back from the command palette restored the previous source selection.'

    Invoke-Button $process $main 'Paleta ukazov'
    $palette = Wait-For 'the command palette for Find Usages' { Find-Window $process 'Paleta ukazov' }
    $paletteQuery = Wait-For 'the Find Usages command search field' { Find-Control $palette $queryName ($controlType::Edit) }
    $paletteHandle = $paletteQuery.Current.NativeWindowHandle
    $native::SetEdit($process.Id, $paletteHandle, ('Poi' + [char]0x0161 + [char]0x010D + 'i uporabe simbola'))
    $native::PressKey($process.Id, $paletteHandle, 0x0D, 0x1C)
    $usesCaption = 'Uporabe simbola ' + [char]0x00B7 + ' 2'
    $uses = Wait-For 'exactly two uses of the same symbol' { Find-Window $process $usesCaption }
    $filter = Wait-For 'the usage filter' { Find-Control $uses 'Filtriraj po datoteki ali kodi' ($controlType::Edit) }
    $handle = $filter.Current.NativeWindowHandle
    $native::SetEdit($process.Id, $handle, 'other-use.arcticc')
    $native::PressKey($process.Id, $handle, 0x0D, 0x1C)
    $other = Wait-For 'the cross-file usage' { Find-EditorWindow $process 'other-use.arcticc' }
    Wait-ForSelectedText $process $other $otherUse 'Tocka'
    if ([IO.File]::ReadAllText($modulePath) -cne $moduleDisk) { throw 'Find Usages changed the on-disk module.' }
    Write-Output 'PASS Find Usages found both calls through different aliases, excluded a same-named decoy and selected the exact cross-file identifier.'
    Open-File $process $other $mainPath
    $main = Wait-For 'return to the project entry tab' { Find-EditorWindow $process 'main.arcticc' }

    Invoke-Button $process $main 'Iskanje po projektu'
    $search = Wait-For 'the project search dialog' { Find-Window $process 'Iskanje po projektu' }
    $query = Wait-For 'the project search field' { Find-Control $search 'Iskani niz' ($controlType::Edit) }
    $native::SetEdit($process.Id, $query.Current.NativeWindowHandle, $searchText)
    Invoke-Button $process $search ('I' + [char]0x0161 + [char]0x010D + 'i')
    $oneHit = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Zadetki: 1')
    Wait-For 'exactly one result from the unsaved module' { $search.FindFirst($scope::Descendants, $oneHit) } | Out-Null
    Invoke-Button $process $search 'Odpri zadetek'
    $module = Wait-For 'project search to open the result tab' { Find-EditorWindow $process 'lib.arcticc' -Dirty }
    Wait-ForSelectedText $process $module $moduleOpen $searchText
    Write-Output 'PASS Project search used the unsaved buffer, skipped the duplicate in obj and selected the exact match.'

    $secondLine = [char]0x00B0 + ' SMOKE_ONLY_IN_OPEN_LOB ' + [char]0x00B0
    $moduleEditor = Wait-For 'the unsaved module editor' { Find-TextControl $process $module $moduleOpen }
    $native::ReplaceEditor($process.Id, $moduleEditor.Current.NativeWindowHandle, ($moduleOpen + "`n" + $secondLine))
    [IO.File]::WriteAllText((Join-Path $project 'excluded.arcticc'), ('print("' + $searchText + '");'), $utf8)
    Invoke-Button $process $module 'Iskanje po projektu'
    $search = Wait-For 'the regex search dialog' { Find-Window $process 'Iskanje po projektu' }
    foreach ($option in @('Regex', 'Predogled zamenjav')) {
        $check = Wait-For $option { Find-Control $search $option ($controlType::CheckBox) }
        $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    }
    $regexFields = @{
        'Iskani niz' = 'SMOKE_ONLY_IN_OPEN_(L.B)'
        ('Vklju' + [char]0x010D + 'i datoteke') = '*.arcticc'
        ('Izklju' + [char]0x010D + 'i datoteke') = 'excluded.arcticc'
        'Zamenjaj z' = 'PREVIEWED_$1'
    }
    foreach ($field in $regexFields.GetEnumerator()) {
        $fieldInput = Wait-For $field.Key { Find-Control $search $field.Key ($controlType::Edit) }
        $native::SetEdit($process.Id, $fieldInput.Current.NativeWindowHandle, $field.Value)
    }
    Invoke-Button $process $search 'Pripravi predogled'
    $moduleRow = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'lib.arcticc')
    $excludedRow = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'excluded.arcticc')
    $resultListName = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Zadetki iskanja')
    $resultList = Wait-For 'the list of replacement changes' { $search.FindFirst($scope::Descendants, $resultListName) }
    try {
        $row = Wait-For 'two separate line changes in the module' {
            $foundRows = $resultList.FindAll($scope::Children, $moduleRow)
            if ($foundRows.Count -eq 2) { $foundRows[0] }
        }
    }
    catch {
        $controls = $search.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($control in $controls) {
            $name = $control.Current.Name
            if ($name.StartsWith('Spremembe:') -or $name.EndsWith('.arcticc') -or $name.StartsWith('Iskanja')) {
                Write-Warning ($control.Current.ControlType.ProgrammaticName + ' ' + $name)
            }
        }
        throw
    }
    if ($null -ne $search.FindFirst($scope::Descendants, $excludedRow)) { throw 'The exclude filter was ignored.' }
    if ([IO.File]::ReadAllText($modulePath) -cne $moduleDisk) { throw 'Replacement preview changed the file.' }
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $updated = $moduleOpen.Replace($searchText, 'PREVIEWED_LIB')
    try {
        Wait-For 'full removed and added lines in the read-only diff' {
            $details = Find-TextControl $process $search $moduleOpen
            if ($null -ne $details) {
                $diffText = $native::Read($process.Id, $details.Current.NativeWindowHandle)
                $diffText.Contains(([char]0x2212 + '  ' + $moduleOpen)) -and $diffText.Contains('+  ' + $updated)
            }
        } | Out-Null
    }
    catch {
        foreach ($control in $search.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            $state = $control.Current
            if ($state.ClassName -match 'RichEdit' -and $state.NativeWindowHandle -ne 0) {
                Write-Warning ('Diff pane offscreen=' + $state.IsOffscreen + ': ' + $native::Read($process.Id, $state.NativeWindowHandle))
            }
        }
        throw
    }
    Invoke-Button $process $search 'Uporabi izbrane'
    $module = Wait-For 'the updated unsaved lib.arcticc tab' { Find-EditorWindow $process 'lib.arcticc' -Dirty }
    Wait-For 'selected replacement and unchanged second line' {
        (Find-TextControl $process $module $updated) -and (Find-TextControl $process $module $secondLine)
    } | Out-Null
    if ([IO.File]::ReadAllText($modulePath) -cne $moduleDisk) { throw 'Applying the replacement saved it to disk.' }
    Write-Output 'PASS Regex preview showed full removed and added lines, honored the glob filter and changed only the selected unsaved line.'

    [IO.File]::WriteAllText($layoutPath, $layoutSource, $utf8)
    Open-File $process $module $layoutPath
    $layout = Wait-For 'the Designer layout tab' { Find-EditorWindow $process 'layout.arcticui' }
    $widget = Wait-For 'the Designer preview button with an existing handler' {
        Find-Control $layout 'Testiraj dogodek' ($controlType::Button)
    }
    $native::ClickPreview($process.Id, $widget.Current.NativeWindowHandle)
    Invoke-Button $process $layout 'Pojdi na definicijo'
    $main = Wait-For 'the existing click handler in main.arcticc' { Find-EditorWindow $process 'main.arcticc' }
    Wait-ForSelectedText $process $main $mainSource 'Potrdi'
    if ([IO.File]::ReadAllText($mainPath) -cne $mainSource -or [IO.File]::ReadAllText($layoutPath) -cne $layoutSource) {
        throw 'Designer navigation changed a saved file.'
    }
    Write-Output 'PASS Designer Go to Definition selects the existing event handler without modifying markup or code.'

    Open-File $process $main $nestedPath
    $nested = Wait-For 'the separate hosted nested-function tab' { Find-EditorWindow $process 'nested.arcticc' }
    $editor = Wait-For 'the original nested-function source' { Find-TextControl $process $nested $nestedSource }
    $handle = $editor.Current.NativeWindowHandle
    $caret = $nestedSource.IndexOf('Old(input)', [StringComparison]::Ordinal) + 1
    $native::Select($process.Id, $handle, $caret, $caret)
    Invoke-Button $process $nested 'Paleta ukazov'
    $palette = Wait-For 'the command palette for Rename' { Find-Window $process 'Paleta ukazov' }
    $paletteQuery = Wait-For 'the Rename command search field' { Find-Control $palette $queryName ($controlType::Edit) }
    $paletteHandle = $paletteQuery.Current.NativeWindowHandle
    $native::SetEdit($process.Id, $paletteHandle, 'Preimenuj simbol')
    $native::PressKey($process.Id, $paletteHandle, 0x0D, 0x1C)
    $rename = Wait-For 'the Rename preview dialog' { Find-Window $process 'Preimenuj simbol' }
    Wait-ForButtonState $rename 'Uporabi preimenovanje' $false
    $name = Wait-For 'the new symbol name field' { Find-Control $rename 'Novo ime simbola' ($controlType::Edit) }
    $native::SetEdit($process.Id, $name.Current.NativeWindowHandle, 'NewStep')
    Invoke-Button $process $rename 'Pripravi predogled'
    $previewName = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Koda po preimenovanju')
    Wait-For 'the exact renamed declaration and call in the preview' {
        $preview = $rename.FindFirst($scope::Descendants, $previewName)
        if ($null -ne $preview -and $preview.Current.NativeWindowHandle -ne 0) {
            $native::Read($process.Id, $preview.Current.NativeWindowHandle) -ceq $renamedSource
        }
    } | Out-Null
    if ($native::Read($process.Id, $handle) -cne $nestedSource -or [IO.File]::ReadAllText($nestedPath) -cne $nestedSource) {
        throw 'Preparing the rename preview modified the editor or the saved source.'
    }
    Invoke-Button $process $rename 'Uporabi preimenovanje'
    $nested = Wait-For 'the applied rename in an unsaved tab' { Find-EditorWindow $process 'nested.arcticc' -Dirty }
    Wait-ForSelectedText $process $nested $renamedSource 'NewStep'
    if ($native::Read($process.Id, $handle) -cne $renamedSource -or [IO.File]::ReadAllText($nestedPath) -cne $nestedSource) {
        throw 'Applying the rename did not modify only the editor buffer.'
    }
    Write-Output 'PASS Rename preview left the editor and saved file intact. Apply renamed the nested declaration and exact call in the unsaved editor.'

    $native::ReplaceEditor($process.Id, $handle, $completionSource)
    $editor = Wait-For 'the source with an incomplete local identifier' { Find-TextControl $process $nested $completionSource }
    $editor.SetFocus()
    $handle = $editor.Current.NativeWindowHandle
    $caret = $completionSource.IndexOf('localSugWrong', [StringComparison]::Ordinal) + 'localSug'.Length
    $native::Select($process.Id, $handle, $caret, $caret)
    Wait-For 'Ctrl+Space to be sent to the focused fixture editor' {
        [ArcticCIdeNavigationSmoke.KeyboardShortcut]::TrySend($process.Id, $handle)
    } | Out-Null
    Wait-For 'the local completion list' {
        $suggestions = Find-Control $nested 'Predlogi lokalnih simbolov' ($controlType::List)
        if ($null -ne $suggestions -and !$suggestions.Current.IsOffscreen) { $suggestions }
    } | Out-Null
    $native::PressKey($process.Id, $handle, 0x09, 0x0F) # VK_TAB
    Wait-For 'Tab to replace exactly the incomplete identifier' { $native::Read($process.Id, $handle) -ceq $renamedSource } | Out-Null
    if ([IO.File]::ReadAllText($nestedPath) -cne $nestedSource) { throw 'Completing the identifier saved the file before Save.' }
    Invoke-Button $process $nested 'Shrani datoteko'
    Wait-For 'the explicit save of the resulting source' { [IO.File]::ReadAllText($nestedPath) -ceq $renamedSource } | Out-Null
    $nested = Wait-For 'the clean nested-function tab' { Find-EditorWindow $process 'nested.arcticc' }
    Write-Output 'PASS Ctrl+Space presented local symbols and Tab replaced the full identifier. Only explicit Save wrote the edited file.'

    $native::Close($process.Id, $nested.Current.NativeWindowHandle)
    $discard = Wait-For 'the close prompt for the scratch module' { Find-Window $process 'ArcticC IDE' }
    $native::ClickNativeDialogButton($process.Id, $discard.Current.NativeWindowHandle, 7) # IDNO
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
        if (!$process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
        $process.Dispose()
    }
    if ($passed) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        $attributes = [IO.File]::GetAttributes($resolvedScratch)
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine [IO.Path]::GetDirectoryName($scratch) -or
            ($attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The smoke workspace resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    } else {
        Write-Warning "Smoke fixtures kept at $scratch"
    }
}
