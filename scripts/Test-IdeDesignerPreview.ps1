#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'Hosted')]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [Parameter(ParameterSetName = 'Hosted')]
    [switch] $VerifyOccupiedPort,
    [Parameter(ParameterSetName = 'Hosted')]
    [switch] $VerifyConstraints,
    [Parameter(Mandatory = $true, ParameterSetName = 'System')]
    [string] $QemuPath,
    [Parameter(ParameterSetName = 'System')]
    [string] $OsExamplePath,
    [Parameter(ParameterSetName = 'System')]
    [switch] $VerifySystemProfile,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
    $forward = @('-IdePath', $exe, '-TimeoutSeconds', $TimeoutSeconds)
    if ($VerifyOccupiedPort) { $forward += '-VerifyOccupiedPort' }
    if ($VerifyConstraints) { $forward += '-VerifyConstraints' }
    if ($QemuPath) { $forward += @('-QemuPath', (Resolve-Path -LiteralPath $QemuPath).ProviderPath) }
    if ($OsExamplePath) { $forward += @('-OsExamplePath', (Resolve-Path -LiteralPath $OsExamplePath).ProviderPath) }
    if ($VerifySystemProfile) { $forward += '-VerifySystemProfile' }
    & $windowsPowerShell -NoProfile -STA -File $PSCommandPath @forward
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')
Add-Type -AssemblyName System.Net.Http

function Find-VisibleName($Parent, [string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name)
    foreach ($candidate in $Parent.FindAll($scope::Descendants, $condition)) {
        if (!$candidate.Current.IsOffscreen) { return $candidate }
    }
    return $null
}

function Find-Widget($Tree, [string] $Caption) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::TreeItem)
    foreach ($item in $Tree.FindAll($scope::Descendants, $condition)) {
        if ($item.Current.Name.Contains($Caption)) { return $item }
        $expand = $null
        if ($item.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$expand) -and
            $expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            $expand.Expand()
        }
    }
    return $null
}

function Find-WidgetTree($Window) {
    $tree = Find-Control $Window 'Drevo gradnikov' ($controlType::Tree)
    if ($null -ne $tree -and !$tree.Current.IsOffscreen) { return $tree }
    return $null
}

function Select-AutomationItem($Item) {
    $selection = $Item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
}

function Get-ControlText($Process, $Control) {
    if ($Control.Current.NativeWindowHandle -eq 0) { return $Control.Current.Name }
    return $native::Read($Process.Id, $Control.Current.NativeWindowHandle)
}

function Wait-ForInputValue($Process, $Window, [string] $Name, [string] $Expected) {
    return Wait-For "'$Name' reading '$Expected'" {
        $field = Find-Control $Window $Name ($controlType::Edit)
        if ($null -ne $field -and !$field.Current.IsOffscreen -and (Get-ControlText $Process $field) -ceq $Expected) { $field }
    }
}

function Show-PreviewPane($Window) {
    $activities = Wait-For 'the activity tab strip' { Find-VisibleName $Window 'Dejavnosti projekta' }
    $previewTab = Wait-For 'the Preview activity tab' { Find-Control $activities 'Predogled' ($controlType::TabItem) }
    Select-AutomationItem $previewTab
}

function Wait-ForPreviewState($Process, $Window, [string] $ExpectedState) {
    return Wait-For "the '$ExpectedState' preview state" {
        $state = Find-Control $Window 'Stanje predogleda' ($controlType::StatusBar)
        if ($null -eq $state) { $state = Find-Control $Window 'Stanje predogleda' ($controlType::Text) }
        if ($null -ne $state -and !$state.Current.IsOffscreen -and
            (Get-ControlText $Process $state) -ceq $ExpectedState) { $state }
    }
}

function Start-BrowserPreview($Process, $Window, [int] $Port) {
    if ($VerifySystemProfile) {
        Invoke-Button $Process $Window 'XML'
        $source = Wait-For 'the OS layout source to receive F5' { Find-TextControl $Process $Window '<Window' }
        $native::PressKey($Process.Id, $source.Current.NativeWindowHandle, 0x74, 0x3F)
    } else {
        Invoke-Button $Process $Window 'Predogled v brskalniku'
    }
    $dialog = Wait-For 'the browser preview launch dialog' { Find-Window $Process ($startCaption + ' vizualno aplikacijo') }
    $autoOpen = Wait-For 'the automatic browser checkbox' {
        Find-Control $dialog 'Samodejno odpri v brskalniku' ($controlType::CheckBox)
    }
    $toggle = $autoOpen.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) { $toggle.Toggle() }
    Wait-For 'the browser auto-open setting to be disabled' {
        $toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off
    } | Out-Null

    $number = Wait-For 'the server port setting' { Find-VisibleName $dialog $portName }
    $range = $null
    if ($number.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$range)) {
        $range.SetValue([double]$Port)
    } else {
        $editType = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::Edit)
        $field = Wait-For 'the port number edit field' { $number.FindFirst($scope::Descendants, $editType) }
        $native::SetEdit($Process.Id, $field.Current.NativeWindowHandle, [string]$Port)
    }
    if ($qemu) { Assert-NoQemu }
    Invoke-Button $Process $dialog $startCaption
    Wait-For 'the browser preview dialog to close' { $null -eq (Find-Window $Process ($startCaption + ' vizualno aplikacijo')) } | Out-Null
}

function New-LoopbackListener {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Server.ExclusiveAddressUse = $true
    $listener.Start()
    return $listener
}

function Test-LoopbackPort([int] $Port) {
    $client = [Net.Sockets.TcpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
    try {
        $connection = $client.ConnectAsync([Net.IPAddress]::Loopback, $Port)
        return $connection.Wait(300) -and $client.Connected
    } catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause -is [Net.Sockets.SocketException] -and
            $cause.SocketErrorCode -eq [Net.Sockets.SocketError]::ConnectionRefused) { return $false }
        throw
    } finally { $client.Dispose() }
}

function Copy-OsSources([string] $From, [string] $To, [string] $ExcludedDisk) {
    [IO.Directory]::CreateDirectory($To) | Out-Null
    foreach ($entry in Get-ChildItem -LiteralPath $From -Force) {
        if ($entry.Name.StartsWith('.') -or $entry.Name -in @('bin', 'obj', 'artifacts') -or $entry.FullName -ieq $ExcludedDisk) { continue }
        $destination = Join-Path $To $entry.Name
        if ($entry.PSIsContainer -or $entry.Extension -in @('.arcticc', '.arcticui', '.png', '.svg', '.pgm')) {
            if ($entry.Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Device)) {
                throw "The OS smoke fixture cannot copy links or devices: '$($entry.FullName)'."
            }
            if ($entry.PSIsContainer) { Copy-OsSources $entry.FullName $destination $ExcludedDisk }
            else { [IO.File]::Copy($entry.FullName, $destination) }
        }
    }
}

function New-OsFixture([string] $Source, [string] $Destination, [string] $Disk) {
    $manifestPath = Join-Path $Source 'arcticc.json'
    $manifestEntry = Get-Item -LiteralPath $manifestPath
    if ($manifestEntry.PSIsContainer -or ($manifestEntry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Pass an OS project with a regular arcticc.json manifest.'
    }
    $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    $target = $manifest.PSObject.Properties['target']
    if ($null -eq $target -or $target.Value -cne 'freestanding') { throw 'The OS fixture project must be freestanding.' }
    $storage = $manifest.PSObject.Properties['storage']
    $excluded = if ($null -ne $storage -and $storage.Value -is [string] -and $storage.Value.Length -gt 0) {
        [IO.Path]::GetFullPath([IO.Path]::Combine($Source, $storage.Value))
    } else { '' }
    Copy-OsSources $Source $Destination $excluded
    if (Test-Path -LiteralPath $Disk) { throw 'The smoke storage image must be created by the preview from an absent path.' }
    $manifest | Add-Member -NotePropertyName storage -NotePropertyValue ([IO.Path]::GetFileName($Disk)) -Force
    [IO.File]::WriteAllText((Join-Path $Destination 'arcticc.json'), ($manifest | ConvertTo-Json -Depth 30), $utf8)
}

function Get-QemuChildren {
    Get-CimInstance Win32_Process -Filter "Name LIKE 'qemu-system-%' OR Name LIKE 'qemu-kvm%'"
}

function Assert-NoQemu {
    $guests = @(Get-QemuChildren)
    if ($guests.Count -ne 0) { throw 'Close the existing QEMU instance before running the one-machine OS smoke.' }
}

function Test-OwnedQemu($Guest, $Editor) {
    if ($Guest.ParentProcessId -ne $Editor.Id -or $Guest.ExecutablePath -ine $qemu -or !$Guest.CommandLine) { return $false }
    $argv = [ArcticCIdeSmokeSupport.QemuArguments]::Split($Guest.CommandLine)
    $kernelIndex = [Array]::IndexOf($argv, '-kernel')
    if ($kernelIndex -lt 0 -or $kernelIndex + 1 -ge $argv.Length) { return $false }
    $kernel = $argv[$kernelIndex + 1]
    if (!$kernel.StartsWith($osWork + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($kernel) -cne 'preview.bin') { return $false }
    $files = @(Get-QemuBlockDevices $argv | Where-Object driver -CEQ 'file')
    return $files.Count -eq 1 -and $files[0].filename -ieq $osDisk
}

function Get-QemuBlockDevices([string[]] $Arguments) {
    for ($index = 0; $index -lt $Arguments.Length - 1; $index++) {
        if ($Arguments[$index] -ceq '-blockdev') { $Arguments[$index + 1] | ConvertFrom-Json }
    }
}

function Assert-OsGuest($Editor) {
    $guests = @(Get-QemuChildren)
    if ($guests.Count -ne 1 -or !(Test-OwnedQemu $guests[0] $Editor)) {
        throw 'Expected exactly one QEMU process owned by the disposable smoke project.'
    }
    $guest = $guests[0]
    $argv = [ArcticCIdeSmokeSupport.QemuArguments]::Split($guest.CommandLine)
    foreach ($option in @(@('-machine', 'pc,accel=tcg'), @('-m', '32M'), @('-smp', '1'), @('-nic', 'none'), @('-display', 'none'))) {
        $index = [Array]::IndexOf($argv, $option[0])
        if ($index -lt 0 -or $index + 1 -ge $argv.Length -or $argv[$index + 1] -cne $option[1]) {
            throw "Unexpected OS preview QEMU option: '$($option -join ' ')'."
        }
    }
    if ('-nodefaults' -cnotin $argv -or '-no-user-config' -cnotin $argv -or
        @($argv | Where-Object { $_ -match '^-(drive|hd[a-d]|fd[a-b]|cdrom|net|netdev|enable-kvm)$' }).Count -ne 0) {
        throw 'QEMU did not use the isolated default-disabled configuration.'
    }
    $blocks = @(Get-QemuBlockDevices $argv)
    if ($blocks.Count -ne 2 -or $blocks[0].driver -cne 'file' -or $blocks[0].filename -ine $osDisk -or
        $blocks[1].driver -cne 'raw' -or $blocks[1].file -cne $blocks[0].'node-name' -or
        (Get-Item -LiteralPath $osDisk).Length -ne 1048576) {
        throw 'The sole QEMU disk must be the newly created 1 MiB raw ArcticFS fixture.'
    }
    return $guest
}

function Assert-OsFrame($Client, [string] $Url) {
    $response = $Client.GetAsync($Url + 'frame.png').GetAwaiter().GetResult()
    try {
        $response.EnsureSuccessStatusCode() | Out-Null
        $png = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        # PNG signature, 13-byte IHDR and big-endian width/height of the 1024 x 768 reference framebuffer.
        $header = '89-50-4E-47-0D-0A-1A-0A-00-00-00-0D-49-48-44-52-00-00-04-00-00-00-03-00'
        if ($response.Content.Headers.ContentType.MediaType -ine 'image/png' -or $png.Length -le 33 -or
            [BitConverter]::ToString($png, 0, 24) -cne $header) {
            throw 'The live OS frame endpoint did not return a 1024 x 768 PNG.'
        }
    } finally { $response.Dispose() }
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$qemu = ''
if ($PSCmdlet.ParameterSetName -eq 'System') {
    $qemuFile = Get-Item -LiteralPath $QemuPath
    if ($qemuFile.PSIsContainer -or $qemuFile.Name -notin @('qemu-system-i386.exe', 'qemu-system-x86_64.exe') -or
        $qemuFile.FullName -notmatch '^[A-Za-z]:[\\/]' -or ($qemuFile.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Pass the full path of a trusted local QEMU i386 or x86_64 executable.'
    }
    $qemu = $qemuFile.FullName
    if (!$OsExamplePath) { $OsExamplePath = Join-Path $PSScriptRoot '..\Examples\freestanding-os' }
    $osExample = Get-Item -LiteralPath $OsExamplePath
    if (!$osExample.PSIsContainer -or ($osExample.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Pass the directory of a freestanding ArcticC OS project.'
    }
    Assert-NoQemu

    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticCIdeSmokeSupport
{
    public static class QemuArguments
    {
        [DllImport("shell32.dll", EntryPoint = "CommandLineToArgvW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetArguments(string commandLine, out int count);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        public static string[] Split(string commandLine)
        {
            int count;
            IntPtr argv = GetArguments(commandLine, out count);
            if (argv == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var args = new string[count];
                for (int i = 0; i < count; i++)
                    args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                return args;
            }
            finally { LocalFree(argv); }
        }
    }
}
'@
}
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-designer-preview-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'visual project'
$stateRoot = Join-Path $scratch 'state'
$osWork = Join-Path $scratch 'vm work'
$osDisk = Join-Path $project 'smoke-system.img'
$layoutPath = Join-Path $project 'layout.arcticui'
$layoutSource = @'
<Window Title="Smoke layout" Width="420">
    <StackPanel>
        <StackPanel>
            <Button Text="DesignerLeafOriginal" Click="Potrdi" Width="180" Height="42" />
        </StackPanel>
        <TextBlock Text="DesignerSiblingOriginal" />
    </StackPanel>
</Window>
'@
if ($VerifyConstraints) {
    $responsive = @'
    <ConstraintLayout Height="90">
        <TextBlock Text="ResponsiveReference" LayoutId="reference" Width="140" Height="22"
                   LeftTo="parent.Left" LeftMargin="18" TopTo="parent.Top" />
        <Button Text="ResponsiveAction" Width="85" Height="36" Click="Potrdi"
                RightTo="parent.Right" RightMargin="12" TopTo="reference.Bottom" TopMargin="4" />
    </ConstraintLayout>
'@
    $start = $layoutSource.IndexOf('    <StackPanel>', [StringComparison]::Ordinal)
    $layoutSource = $layoutSource.Insert($start, "$responsive`n")
}
$backend = 'func Potrdi(value) { return value; }'
$startCaption = 'Za' + [char]0x017E + 'eni'
$portName = 'Vrata stre' + [char]0x017E + 'nika'
$process = $null
$reserved = $null
$http = $null
$passed = $false

function Test-DesignerLayout($Process, $Layout) {
    $tree = Wait-For 'the Designer widget tree' { Find-WidgetTree $layout }
    $leaf = Wait-For 'the nested button in the widget tree' { Find-Widget $tree 'DesignerLeafOriginal' }

    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $parent = $walker.GetParent($leaf)
    $outer = if ($null -ne $parent) { $walker.GetParent($parent) }
    if ($null -eq $parent -or $null -eq $outer -or
        $parent.Current.ControlType -ne $controlType::TreeItem -or $outer.Current.ControlType -ne $controlType::TreeItem) {
        throw 'The target button was not nested under two widget-tree entries.'
    }
    Select-AutomationItem $leaf
    $textProperty = Wait-ForInputValue $process $layout 'Besedilo' 'DesignerLeafOriginal'
    $textHandle = $textProperty.Current.NativeWindowHandle
    $native::SetEdit($process.Id, $textHandle, 'DesignerLeafEdited')
    $native::PressKey($process.Id, $textHandle, 0x0D, 0x1C) # VK_RETURN
    $layout = Wait-For 'the changed layout tab' { Find-EditorWindow $process 'layout.arcticui' -Dirty }
    $tree = Wait-For 'the updated Designer widget tree' { Find-WidgetTree $layout }
    Wait-For 'the changed widget caption in the tree' { Find-Widget $tree 'DesignerLeafEdited' } | Out-Null
    Wait-For 'the changed button in the preview' { Find-Control $layout 'DesignerLeafEdited' ($controlType::Button) } | Out-Null

    Invoke-Button $process $layout 'XML'
    $xmlEditor = Wait-For 'the XML synchronized from the properties panel' {
        Find-TextControl $process $layout 'Text="DesignerLeafEdited"'
    }
    $xmlHandle = $xmlEditor.Current.NativeWindowHandle
    $xml = $native::Read($process.Id, $xmlHandle)
    $newXml = $xml.Replace('Text="DesignerSiblingOriginal"', 'Text="DesignerSiblingChanged"')
    if ($newXml -ceq $xml) { throw 'The sibling text fixture was absent from XML.' }
    $native::ReplaceEditor($process.Id, $xmlHandle, $newXml)
    Invoke-Button $process $layout 'Oblikovalnik'
    $tree = Wait-For 'the widget tree reloaded from XML' { Find-WidgetTree $layout }
    Wait-For 'the changed sibling in Designer' { Find-Widget $tree 'DesignerSiblingChanged' } | Out-Null
    $selected = Wait-For 'the retained button after XML reload' { Find-Widget $tree 'DesignerLeafEdited' }
    $selection = $selected.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    Wait-For 'the selected button to be preserved after reload' { $selection.Current.IsSelected } | Out-Null
    Wait-ForInputValue $process $layout 'Besedilo' 'DesignerLeafEdited' | Out-Null
    Invoke-Button $process $layout 'Shrani datoteko'
    Wait-For 'the saved Designer layout' { Find-EditorWindow $process 'layout.arcticui' } | Out-Null
}

function Set-DesignerPreviewWidth($Process, $Window, [int] $Width) {
    $caption = [string]([char]0x0160) + 'irina predogleda (px)'
    $spinner = Wait-For 'the enabled responsive width field' {
        $candidate = Find-VisibleName $Window $caption
        if ($null -ne $candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    $range = $null
    if ($spinner.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$range)) {
        $range.SetValue($Width)
        return
    }

    $field = Find-PreviewDimensionEdit $spinner
    if ($null -eq $field -or $field.Current.NativeWindowHandle -eq 0) { throw 'The preview width control has no editable value.' }
    $field.SetFocus()
    $native::SetEdit($Process.Id, $field.Current.NativeWindowHandle, [string]$Width)
    $native::PressKey($Process.Id, $field.Current.NativeWindowHandle, 0x0D, 0x1C)
}

function Find-PreviewDimensionEdit($Spinner) {
    if ($Spinner.Current.ControlType -eq $controlType::Edit) { return $Spinner }
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::Edit)
    return $Spinner.FindFirst($scope::Descendants, $condition)
}

function Get-DesignerPreviewDimension($Process, $Window, [string] $Caption) {
    $spinner = Find-VisibleName $Window $Caption
    if ($null -eq $spinner) { return $null }
    $range = $null
    if ($spinner.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$range)) {
        return [int]$range.Current.Value
    }
    $field = Find-PreviewDimensionEdit $spinner
    $number = 0
    if ($null -ne $field -and [int]::TryParse((Get-ControlText $Process $field), [ref]$number)) { return $number }
    return $null
}

function Select-DesignerPreviewDevice($Process, $Window, [string] $Name) {
    $selector = Wait-For 'the preview device selector' { Find-Control $Window 'Naprava predogleda' ($controlType::ComboBox) }
    $expand = $selector.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    try {
        $device = Wait-For "the '$Name' device preset" {
            $item = Find-Control $selector $Name ($controlType::ListItem)
            if ($null -ne $item) { return $item }

            # The native ComboBox can host its popup as a separate desktop child.
            $owner = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
            foreach ($ownedWindow in $root.FindAll($scope::Children, $owner)) {
                $item = Find-Control $ownedWindow $Name ($controlType::ListItem)
                if ($null -ne $item) { return $item }
            }
        }
        Select-AutomationItem $device
    } finally {
        if ($expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) { $expand.Collapse() }
    }
    Wait-For "the '$Name' preset to be selected" { (Get-ControlText $Process $selector) -ceq $Name } | Out-Null
}

function Read-ConstraintButton($Window) {
    $button = Find-Control $Window 'ResponsiveAction' ($controlType::Button)
    $canvas = Find-VisibleName $Window 'Platno ConstraintLayout'
    if ($null -eq $button -or $null -eq $canvas) { return }
    $buttonBounds = $button.Current.BoundingRectangle
    $canvasBounds = $canvas.Current.BoundingRectangle
    if ($buttonBounds.Width -gt 0 -and $canvasBounds.Width -gt 0) {
        [pscustomobject]@{
            Left = $buttonBounds.Left - $canvasBounds.Left
            Top = $buttonBounds.Top - $canvasBounds.Top
            Width = $buttonBounds.Width
            Height = $buttonBounds.Height
            CanvasWidth = $canvasBounds.Width
            CanvasHeight = $canvasBounds.Height
        }
    }
}

function Read-ConstraintInspection($Process, $Window) {
    $bounds = Find-VisibleName $Window ('Izra' + [char]0x010D + 'unane meje gradnika')
    $parent = Find-VisibleName $Window 'Nadrejeni gradnik'
    if ($null -eq $bounds -or $null -eq $parent) { return }
    foreach ($readout in @($bounds, $parent)) {
        $value = $null
        if ($readout.Current.ControlType -ne $controlType::Text -or
            ($readout.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$value) -and !$value.Current.IsReadOnly)) {
            throw 'The calculated bounds and parent must be read-only text.'
        }
    }

    $separator = [char]0x00B7
    $times = [char]0x00D7
    $geometry = [regex]::Match((Get-ControlText $Process $bounds), "^X (-?\d+) $separator Y (-?\d+) $separator (\d+) $times (\d+) px$")
    $parentSize = [regex]::Match((Get-ControlText $Process $parent), "^Nadrejeni $separator ConstraintLayout $separator (\d+) $times (\d+) px$")
    if ($geometry.Success -and $parentSize.Success) {
        [pscustomobject]@{
            X = [int]$geometry.Groups[1].Value
            Y = [int]$geometry.Groups[2].Value
            Width = [int]$geometry.Groups[3].Value
            Height = [int]$geometry.Groups[4].Value
            ParentWidth = [int]$parentSize.Groups[1].Value
            ParentHeight = [int]$parentSize.Groups[2].Value
        }
    }
}

function Assert-ConstraintInspection($Inspection, $Preview) {
    if ($Inspection.Width -ne 85 -or $Inspection.Height -ne 36 -or $Inspection.Y -ne 26 -or
        $Inspection.ParentHeight -ne 90 -or ($Inspection.ParentWidth - $Inspection.X - $Inspection.Width) -ne 12) {
        throw 'Properties disagrees with the widget dimensions, parent height or sourced right margin.'
    }

    $scale = $Preview.Width / $Inspection.Width
    if ([Math]::Abs($Preview.Left - $Inspection.X * $scale) -gt 3 -or
        [Math]::Abs($Preview.Top - $Inspection.Y * $scale) -gt 3 -or
        [Math]::Abs($Preview.Height - $Inspection.Height * $scale) -gt 3 -or
        [Math]::Abs($Preview.CanvasWidth - $Inspection.ParentWidth * $scale) -gt 3 -or
        [Math]::Abs($Preview.CanvasHeight - $Inspection.ParentHeight * $scale) -gt 3) {
        throw 'Properties logical pixels do not match the live button and ConstraintLayout bounds.'
    }
}

function Test-ResponsiveDesigner($Process, $Window) {
    $fit = Wait-For 'the responsive preview fit toggle' { Find-VisibleName $Window 'Samodejna velikost predogleda' }
    $toggle = $fit.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) { $toggle.Toggle() }

    Set-DesignerPreviewWidth $Process $Window 210
    $narrow = Wait-For 'responsive narrow preview' {
        $current = Read-ConstraintButton $Window
        if ($null -ne $current -and 85 * $current.CanvasWidth / $current.Width -lt 280) { $current }
    }
    Set-DesignerPreviewWidth $Process $Window 380
    $wide = Wait-For 'responsive horizontal reflow' {
        $current = Read-ConstraintButton $Window
        if ($null -ne $current -and $current.CanvasWidth -gt $narrow.CanvasWidth + 80 -and $current.Left -gt $narrow.Left + 80) { $current }
    }
    if ([Math]::Abs($narrow.Width - $wide.Width) -gt 1 -or
        [Math]::Abs(($narrow.CanvasWidth - $narrow.Left) - ($wide.CanvasWidth - $wide.Left)) -gt 2) {
        throw 'Reflow changed the fixed button width or its right margin.'
    }

    $tree = Wait-For 'the responsive widget tree' { Find-WidgetTree $Window }
    $button = Wait-For 'the responsive button hierarchy entry' { Find-Widget $tree 'ResponsiveAction' }
    Select-AutomationItem $button
    $property = Wait-ForInputValue $Process $Window 'Desna povezava' 'parent.Right'
    $native::SetEdit($Process.Id, $property.Current.NativeWindowHandle, 'reference.Right')
    $native::PressKey($Process.Id, $property.Current.NativeWindowHandle, 0x0D, 0x1C)
    Wait-For 'the responsive button anchored to its sibling' {
        $current = Read-ConstraintButton $Window
        $null -ne $current -and $current.Left -lt $wide.Left - 80
    } | Out-Null
    Invoke-Button $Process $Window 'XML'
    Wait-For 'the anchor in the XML editor' { Find-TextControl $Process $Window 'RightTo="reference.Right"' } | Out-Null
    Invoke-Button $Process $Window 'Oblikovalnik'

    $canvas = Wait-For 'the constraint canvas' { Find-VisibleName $Window 'Platno ConstraintLayout' }
    $action = Wait-For 'the responsive button to reappear' { Find-VisibleName $Window 'ResponsiveAction' }
    $canvasBounds = $canvas.Current.BoundingRectangle
    $actionBounds = $action.Current.BoundingRectangle
    $grip = $native::PreviewChildAt($Process.Id, $canvas.Current.NativeWindowHandle,
        [int]($actionBounds.Right - $canvasBounds.Left), [int]($actionBounds.Top + $actionBounds.Height / 2 - $canvasBounds.Top))
    if ($grip.Count -ne 5 -or $grip[3] -ge $actionBounds.Width / 2 -or $grip[4] -ge $actionBounds.Height) {
        throw 'No visible right anchor handle at the button edge.'
    }
    $middleY = [int]($grip[4] / 2)
    $native::DragPreview($Process.Id, $grip[0], [int]($grip[3] / 2), $middleY,
        [int]($canvasBounds.Right - $grip[1] - 1), $middleY)
    Wait-For 'the responsive button anchors to the parent after drag' {
        $current = Read-ConstraintButton $Window
        $null -ne $current -and [Math]::Abs($current.Left - $wide.Left) -lt 2
    } | Out-Null
    Invoke-Button $Process $Window 'XML'
    Wait-For 'the dragged parent anchor in the XML editor' { Find-TextControl $Process $Window 'RightTo="parent.Right"' } | Out-Null
    Invoke-Button $Process $Window 'Oblikovalnik'
    Invoke-Button $Process $Window 'Shrani datoteko'
    Wait-For 'the saved responsive layout' { Find-EditorWindow $Process 'layout.arcticui' } | Out-Null
    Write-Output 'PASS ConstraintLayout kept its right margin while resizing and updated XML from both a Properties edit and an anchor drag.'
}

function Test-DesignerViewportPresets($Process, $Window) {
    $savedXml = [IO.File]::ReadAllText($layoutPath)
    $widthCaption = [string]([char]0x0160) + 'irina predogleda (px)'
    $heightCaption = 'Vi' + [char]0x0161 + 'ina predogleda (px)'
    $customWidth = Get-DesignerPreviewDimension $Process $Window $widthCaption
    $customHeight = Get-DesignerPreviewDimension $Process $Window $heightCaption
    if ($customWidth -ne 380 -or $customHeight -ne 480) { throw 'The earlier custom artboard was not retained.' }

    $tree = Wait-For 'the responsive widget tree for inspection' { Find-WidgetTree $Window }
    $button = Wait-For 'the widget for calculated bounds inspection' { Find-Widget $tree 'ResponsiveAction' }
    Select-AutomationItem $button
    $fit = Wait-For 'the automatic preview size toggle' { Find-VisibleName $Window 'Samodejna velikost predogleda' }
    $toggle = $fit.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $toggle.Toggle() }

    $separator = [char]0x00B7
    $times = [char]0x00D7
    Select-DesignerPreviewDevice $Process $Window "Tablica $separator 768 $times 1024"
    Wait-For 'the tablet preset dimensions and manual mode' {
        $toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off -and
            (Get-DesignerPreviewDimension $Process $Window $widthCaption) -eq 768 -and
            (Get-DesignerPreviewDimension $Process $Window $heightCaption) -eq 1024
    } | Out-Null

    Select-DesignerPreviewDevice $Process $Window "Telefon $separator 360 $times 640"
    $portrait = Wait-For 'the phone preset and portrait calculated bounds' {
        $inspection = Read-ConstraintInspection $Process $Window
        if ($null -ne $inspection -and $inspection.ParentWidth -lt 360 -and
            (Get-DesignerPreviewDimension $Process $Window $widthCaption) -eq 360 -and
            (Get-DesignerPreviewDimension $Process $Window $heightCaption) -eq 640) { $inspection }
    }
    Assert-ConstraintInspection $portrait (Read-ConstraintButton $Window)

    Invoke-Button $Process $Window 'Zasukaj predogled'
    $landscape = Wait-For 'rotated dimensions and responsive calculated bounds' {
        $inspection = Read-ConstraintInspection $Process $Window
        if ($null -ne $inspection -and $inspection.ParentWidth -gt $portrait.ParentWidth + 40 -and
            $inspection.X -gt $portrait.X + 40 -and (Get-DesignerPreviewDimension $Process $Window $widthCaption) -eq 640 -and
            (Get-DesignerPreviewDimension $Process $Window $heightCaption) -eq 360) { $inspection }
    }
    Assert-ConstraintInspection $landscape (Read-ConstraintButton $Window)

    Select-DesignerPreviewDevice $Process $Window 'Po meri'
    Wait-For 'the previously configured custom dimensions' {
        (Get-DesignerPreviewDimension $Process $Window $widthCaption) -eq $customWidth -and
            (Get-DesignerPreviewDimension $Process $Window $heightCaption) -eq $customHeight
    } | Out-Null
    Wait-For 'the Designer layout to stay clean across preview changes' { Find-EditorWindow $Process 'layout.arcticui' } | Out-Null
    Invoke-Button $Process $Window 'XML'
    $editor = Wait-For 'the unchanged source layout after preview changes' { Find-TextControl $Process $Window 'RightTo="parent.Right"' }
    $normalizedSource = $savedXml.Replace("`r`n", "`n").Replace("`r", "`n")
    if ((Get-ControlText $Process $editor) -cne $normalizedSource -or [IO.File]::ReadAllText($layoutPath) -cne $savedXml) {
        throw 'Changing preview device or orientation modified the layout XML.'
    }
    Invoke-Button $Process $Window 'Oblikovalnik'
    Write-Output 'PASS Tablet and phone presets applied logical dimensions, rotation reflowed the live button, and read-only bounds matched its ConstraintLayout parent.'
    Write-Output 'PASS Returning to custom restored its previous dimensions and left the layout XML intact.'
}

try {
    foreach ($directory in @($project, $stateRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    if ($qemu) {
        [IO.Directory]::CreateDirectory($osWork) | Out-Null
        New-OsFixture $osExample.FullName $project $osDisk
        if ($VerifySystemProfile) {
            $profiles = Join-Path $stateRoot 'ArcticC\run-profiles'
            [IO.Directory]::CreateDirectory($profiles) | Out-Null
            $hasher = [Security.Cryptography.SHA256]::Create()
            try {
                $bytes = [Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($project).ToUpperInvariant())
                $key = ([BitConverter]::ToString($hasher.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
            } finally { $hasher.Dispose() }
            [IO.File]::WriteAllText((Join-Path $profiles "$key.json"),
                '{"selected":"Local OS","profiles":[{"name":"Local OS","arguments":[],"target":"SystemBrowser"}]}', $utf8)
        }
        $childInfo = [Diagnostics.ProcessStartInfo]::new($exe)
        $childInfo.UseShellExecute = $false
        $childInfo.WorkingDirectory = $project
        $childInfo.Arguments = '"' + $project + '"'
        $childInfo.EnvironmentVariables['LOCALAPPDATA'] = $stateRoot
        $childInfo.EnvironmentVariables['TMP'] = $osWork
        $childInfo.EnvironmentVariables['TEMP'] = $osWork
        $childInfo.EnvironmentVariables['ARCTICC_QEMU'] = $qemu
        $process = [Diagnostics.Process]::Start($childInfo)
        $layout = Wait-For 'the temporary OS visual project' {
            $window = Find-EditorWindow $process 'desktop.arcticui'
            if ($null -eq $window) { $window = Find-EditorWindow $process 'layout.arcticui' }
            $window
        }
    } else {
        [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"dependencies":{}}', $utf8)
        [IO.File]::WriteAllText((Join-Path $project 'main.arcticc'), $backend, $utf8)
        [IO.File]::WriteAllText($layoutPath, $layoutSource, $utf8)
        $process = Start-Editor $exe $project $stateRoot ''
        $layout = Wait-For 'the Designer layout tab' { Find-EditorWindow $process 'layout.arcticui' }
        Test-DesignerLayout $process $layout
        Write-Output 'PASS Selecting a nested widget synchronized its properties. Designer and XML edits round-tripped with selection retained.'
        if ($VerifyConstraints) {
            Test-ResponsiveDesigner $process $layout
            Test-DesignerViewportPresets $process $layout
        }
    }

    Show-PreviewPane $layout
    Wait-ForPreviewState $process $layout 'Pripravljen za zagon' | Out-Null
    $reserved = New-LoopbackListener
    $port = ([Net.IPEndPoint]$reserved.LocalEndpoint).Port
    $reserved.Stop()
    $reserved = $null
    $url = "http://127.0.0.1:$port/"

    Start-BrowserPreview $process $layout $port
    Show-PreviewPane $layout
    Wait-ForPreviewState $process $layout 'Deluje' | Out-Null
    Wait-For 'the preview URL' {
        $label = Find-VisibleName $layout 'Naslov predogleda'
        if ($null -ne $label -and (Get-ControlText $process $label) -ceq $url) { $label }
    } | Out-Null
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $http = [Net.Http.HttpClient]::new($handler)
    $http.Timeout = [TimeSpan]::FromSeconds(8)
    if ($qemu) {
        $guest = Assert-OsGuest $process
        $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
            Where-Object Port -eq $port)
        if ($listeners.Count -ne 1 -or !$listeners[0].Address.Equals([Net.IPAddress]::Loopback)) {
            throw 'The OS HTTP preview must listen exclusively on IPv4 loopback.'
        }
        Assert-OsFrame $http $url
        if ((Assert-OsGuest $process).ProcessId -ne $guest.ProcessId) { throw 'The emulator changed while rendering the frame.' }
        Write-Output "PASS OS Preview served a rendered 1024 x 768 PNG at $url from one 32 MiB TCG QEMU (PID $($guest.ProcessId)) with one temporary 1 MiB virtual disk."
        if ($VerifySystemProfile) { Write-Output 'PASS F5 restored the selected OS browser profile and opened its loopback preview.' }
    } else {
        $page = $http.GetStringAsync($url).GetAwaiter().GetResult()
        if (!$page.Contains('DesignerLeafEdited') -or !$page.Contains('DesignerSiblingChanged')) {
            throw 'The loopback page did not reflect the saved Designer and XML edits.'
        }
        Wait-ForButtonState $layout 'Preglej postavitev' $true
        $inspector = $http.GetStringAsync($url + '?inspect=1').GetAwaiter().GetResult()
        if (!$inspector.Contains('id="arctic-layout-inspector"') -or !$inspector.Contains('DesignerLeafEdited') -or
            $page.Contains('id="arctic-layout-inspector"')) {
            throw 'The Layout Inspector was not served exclusively on the Inspector view.'
        }
    }
    Invoke-Button $process $layout 'Ustavi predogled'
    Wait-For 'the preview listener to close' { !(Test-LoopbackPort $port) } | Out-Null
    Wait-ForPreviewState $process $layout 'Ustavljen' | Out-Null
    Wait-ForInputValue $process $layout 'Naslov predogleda' '' | Out-Null
    Wait-ForButtonState $layout 'Ustavi predogled' $false
    Wait-ForButtonState $layout 'Preglej postavitev' $false
    if ($qemu) {
        Wait-For 'the isolated QEMU to exit' { @(Get-QemuChildren).Count -eq 0 } | Out-Null
        Write-Output 'PASS Stop closed the OS preview listener and the single QEMU, cleared the URL and disabled Stop.'
    } else {
        Write-Output 'PASS Hosted Preview reported its private loopback URL, served actual edited markup, and closed the listener on Stop.'
    }

    if ($VerifyOccupiedPort) {
        $reserved = New-LoopbackListener
        $busyPort = ([Net.IPEndPoint]$reserved.LocalEndpoint).Port
        Start-BrowserPreview $process $layout $busyPort
        Show-PreviewPane $layout
        Wait-ForPreviewState $process $layout 'Napaka pri predogledu' | Out-Null
        if (!(Test-LoopbackPort $busyPort)) { throw 'The occupied-port check disturbed its own separate listener.' }
        $reserved.Stop()
        $reserved = $null
        Write-Output 'PASS Hosted Preview surfaced a failed start when its chosen loopback port was occupied.'
    }

    $native::Close($process.Id, $layout.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $http) { $http.Dispose() }
    if ($null -ne $reserved) { $reserved.Stop() }
    if ($null -ne $process) {
        if ($qemu -and !$passed) {
            # Stop the IDE first so a build completing during cleanup cannot start another guest.
            if (!$process.HasExited) {
                $process.Kill()
                if (!$process.WaitForExit(5000)) { Write-Warning 'The smoke IDE did not exit within five seconds.' }
            }
            Get-QemuChildren | Where-Object { Test-OwnedQemu $_ $process } | ForEach-Object {
                $guestProcess = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
                if ($null -ne $guestProcess) {
                    try {
                        if (!$guestProcess.HasExited -and $guestProcess.Path -ieq $qemu) {
                            $guestProcess.Kill()
                            if (!$guestProcess.WaitForExit(5000)) { Write-Warning 'The owned QEMU did not exit within five seconds.' }
                        }
                    } finally { $guestProcess.Dispose() }
                }
            }
        }
        if (!$process.HasExited) {
            Get-CimInstance Win32_Process -Filter ('ParentProcessId=' + $process.Id) | Where-Object {
                $_.ExecutablePath -ieq $exe -and $_.CommandLine -and $_.CommandLine.Contains('--visual-worker') -and $_.CommandLine.Contains($scratch)
            } | ForEach-Object {
                $worker = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
                if ($null -ne $worker -and !$worker.HasExited) { $worker.Kill(); $null = $worker.WaitForExit(5000) }
            }
            $process.Kill()
            $null = $process.WaitForExit(5000)
        }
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
