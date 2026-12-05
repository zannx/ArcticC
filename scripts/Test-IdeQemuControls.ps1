#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [Parameter(Mandatory = $true)]
    [string] $QemuPath,
    [string] $ToolchainDirectory = 'C:\msys64\ucrt64\bin',
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 40,
    [switch] $TemporaryStorage,
    [switch] $MissingGuestReady
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $scenarioArguments = @()
    if ($TemporaryStorage) { $scenarioArguments += '-TemporaryStorage' }
    if ($MissingGuestReady) { $scenarioArguments += '-MissingGuestReady' }
    & $windowsPowerShell -NoProfile -ExecutionPolicy Bypass -STA -File $PSCommandPath `
        -IdePath (Resolve-Path -LiteralPath $IdePath).ProviderPath `
        -QemuPath (Resolve-Path -LiteralPath $QemuPath).ProviderPath `
        -ToolchainDirectory $ToolchainDirectory -TimeoutSeconds $TimeoutSeconds @scenarioArguments
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticCIdeSmokeSupport
{
    public static class QemuControlArguments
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

function Get-QemuProcesses {
    Get-CimInstance Win32_Process -Filter "Name LIKE 'qemu-system-%' OR Name LIKE 'qemu-kvm%'"
}

function Get-QemuOption([string[]] $Arguments, [string] $Option) {
    $index = [Array]::IndexOf($Arguments, $Option)
    if ($index -ge 0 -and $index + 1 -lt $Arguments.Length) { return $Arguments[$index + 1] }
}

function Test-OwnedQemu($Guest, $Editor) {
    if ($Guest.ParentProcessId -ne $Editor.Id -or $Guest.ExecutablePath -ine $qemu -or !$Guest.CommandLine) { return $false }
    $arguments = [ArcticCIdeSmokeSupport.QemuControlArguments]::Split($Guest.CommandLine)
    $kernel = Get-QemuOption $arguments '-kernel'
    return $kernel -and [IO.Path]::IsPathRooted($kernel) -and
        [IO.Path]::GetFullPath($kernel).StartsWith($work + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($kernel) -ceq 'preview.bin'
}

function Assert-QemuConfiguration($Guest) {
    $arguments = [ArcticCIdeSmokeSupport.QemuControlArguments]::Split($Guest.CommandLine)
    foreach ($option in @(@('-machine', 'pc,accel=tcg'), @('-m', '32M'), @('-smp', '1'), @('-nic', 'none'),
            @('-monitor', 'none'), @('-qmp', 'stdio'))) {
        if ((Get-QemuOption $arguments $option[0]) -cne $option[1]) {
            throw "Unexpected QEMU option: '$($option -join ' ')'."
        }
    }
    if ('-S' -cnotin $arguments -or '-nodefaults' -cnotin $arguments -or '-no-user-config' -cnotin $arguments -or
        @($arguments | Where-Object { $_ -cmatch '^-(drive|hd[a-d]|fd[a-b]|cdrom|net|netdev|enable-kvm|gdb|s|virtfs|fsdev|readconfig)$' }).Count -ne 0) {
        throw 'QEMU did not use the isolated configuration.'
    }
    $blockNodes = @()
    for ($i = 1; $i -lt $arguments.Length - 1; $i++) {
        if ($arguments[$i] -ceq '-blockdev') { $blockNodes += ConvertFrom-Json -InputObject $arguments[$i + 1] }
    }
    $diskDevices = @($arguments | Where-Object { $_ -cmatch '^ide-hd,' })
    $serialCount = @(($arguments | Where-Object { $_ -cmatch '^pipe,id=arcticc-(serial|installer|display),' })).Count
    if ($TemporaryStorage) {
        if ($blockNodes.Count -ne 2 -or $blockNodes[0].driver -cne 'file' -or
            $blockNodes[0].filename -ine $testDisk -or $blockNodes[1].driver -cne 'raw' -or
            $blockNodes[1].file -cne $blockNodes[0].'node-name' -or $diskDevices.Count -ne 1 -or
            $diskDevices[0] -cne ('ide-hd,drive=' + $blockNodes[1].'node-name' + ',bus=ide.0,unit=0') -or $serialCount -ne 3) {
            throw 'QEMU used a storage or serial device outside the temporary ArcticFS setup.'
        }
        $storage = Get-Item -LiteralPath $testDisk
        if ($storage.Length -ne 1MB -or ($storage.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The attached storage is not a regular 1 MiB temporary image.'
        }
    } elseif ($blockNodes.Count -ne 0 -or $diskDevices.Count -ne 0 -or $serialCount -ne 1) {
        throw 'The diskless preview must use a single duplex guest serial pipe and no disks.'
    }
    if ((Get-QemuOption $arguments '-serial') -cne 'chardev:arcticc-serial') {
        throw 'The guest serial pipe must be separate from the private QMP stdio channel.'
    }
}

function Read-ControlText($Process, $Window, [string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name)
    $control = $Window.FindFirst($scope::Descendants, $condition)
    if ($null -eq $control -or $control.Current.NativeWindowHandle -eq 0) { return '' }
    $text = $native::Read($Process.Id, $control.Current.NativeWindowHandle)
    if (!$text) { $text = $control.Current.HelpText }
    return [string]$text
}

function Wait-ForPreviewState($Process, $Window, [string] $State) {
    Wait-For "the '$State' preview state" {
        $status = Find-Control $Window 'Stanje predogleda' ($controlType::StatusBar)
        if ($null -eq $status -or !$status.Current.NativeWindowHandle) { return $false }
        $actual = $native::Read($Process.Id, $status.Current.NativeWindowHandle)
        if ($actual -ceq 'Napaka pri predogledu' -and $State -cne $actual) {
            $detail = Read-ControlText $Process $Window 'Podrobnosti predogleda'
            $trace = Read-ControlText $Process $Window $timelineName
            throw "QEMU preview failed: $detail`n$trace"
        }
        $actual -ceq $State
    } | Out-Null
}

function Assert-Png([string] $Path) {
    $image = [Drawing.Image]::FromFile($Path)
    try {
        if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
            $image.Width -le 0 -or $image.Height -le 0) {
            throw 'The QEMU screenshot is not a valid PNG frame.'
        }
        return "$($image.Width) x $($image.Height)"
    } finally { $image.Dispose() }
}

function Test-PreviewCommands($Process, $Window, $Guest, [string] $Screenshot) {
    Wait-ForPreviewState $Process $Window 'Deluje'
    $guestReadyEvidence = 'serijski izpis gosta  ' + [char]0x00B7 + '  GUI ready'
    if (!(Read-ControlText $Process $Window $timelineName).Contains($guestReadyEvidence)) {
        throw 'The ready state omitted the serial source of the guest marker.'
    }

    Invoke-Button $Process $Window 'Premor'
    Wait-ForPreviewState $Process $Window 'V premoru'
    Wait-ForButtonState $Window 'Premor' $false
    Invoke-Button $Process $Window 'Zajemi PNG'
    $picker = Wait-For 'the PNG save dialog' { Find-Window $Process 'Shrani posnetek QEMU' }
    $native::ClickNativeDialogButton($Process.Id, $picker.Current.NativeWindowHandle, 1)
    Wait-ForButtonState $Window 'Nadaljuj' $true
    Wait-For 'the saved QEMU screenshot' { Test-Path -LiteralPath $Screenshot -PathType Leaf } | Out-Null
    $size = Assert-Png $Screenshot

    Invoke-Button $Process $Window 'Nadaljuj'
    Wait-ForPreviewState $Process $Window 'Deluje'
    Wait-ForButtonState $Window 'Nadaljuj' $false
    $sameGuest = @(Get-QemuProcesses)
    if ($sameGuest.Count -ne 1 -or $sameGuest[0].ProcessId -ne $Guest.ProcessId -or
        $sameGuest[0].CreationDate -ne $Guest.CreationDate) {
        throw 'Pausing, capturing and resuming must retain the original QEMU instance.'
    }
    Write-Output "PASS Paused and resumed the same guest and saved a valid $size PNG while paused."

    Invoke-Button $Process $Window 'Ustavi predogled'
    Wait-ForPreviewState $Process $Window 'Ustavljen'
    if (!(Read-ControlText $Process $Window $timelineName).Contains('GUI ready')) {
        throw 'Stopping the preview lost the completed boot timeline.'
    }
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$qemuFile = Get-Item -LiteralPath $QemuPath
if ($qemuFile.PSIsContainer -or $qemuFile.Name -notin @('qemu-system-i386.exe', 'qemu-system-x86_64.exe') -or
    $qemuFile.FullName -notmatch '^[A-Za-z]:[\\/]' -or
    ($qemuFile.Attributes -band ([IO.FileAttributes]::Device -bor [IO.FileAttributes]::ReparsePoint))) {
    throw 'Pass the path of a trusted local QEMU i386 or x86_64 executable.'
}
$qemu = $qemuFile.FullName
$gcc = (Resolve-Path -LiteralPath (Join-Path $ToolchainDirectory 'gcc.exe')).ProviderPath
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-qemu-controls-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'project'
$work = Join-Path $scratch 'vm work'
$stateRoot = Join-Path $scratch 'state'
$screenshot = Join-Path $project 'arcticc-os.png'
$testDisk = Join-Path $project 'qa-system.img'
$fixture = Join-Path $PSScriptRoot '..\Examples\freestanding-visual-constraints'
$timelineName = [string]([char]0x010C) + 'asovnica zagona'
$process = $null
$passed = $false

try {
    foreach ($directory in @($project, $work, $stateRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    foreach ($file in @('main.arcticc', 'layout.arcticui')) {
        [IO.File]::Copy((Join-Path $fixture $file), (Join-Path $project $file))
    }
    if ($MissingGuestReady) {
        $main = Join-Path $project 'main.arcticc'
        [IO.File]::WriteAllText($main, "readChar();`n" + [IO.File]::ReadAllText($main), $utf8)
    }
    $manifest = @{ target = 'freestanding'; dependencies = @{} }
    if ($TemporaryStorage) { $manifest['storage'] = 'qa-system.img' }
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), (ConvertTo-Json -InputObject $manifest -Compress), $utf8)

    $info = [Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $project
    $info.Arguments = '"' + $project + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $stateRoot
    $info.EnvironmentVariables['TMP'] = $work
    $info.EnvironmentVariables['TEMP'] = $work
    $info.EnvironmentVariables['ARCTICC_QEMU'] = $qemu
    $info.EnvironmentVariables['PATH'] = [IO.Path]::GetDirectoryName($gcc) + ';' + $info.EnvironmentVariables['PATH']
    if (@(Get-QemuProcesses).Count -ne 0) { throw 'Close existing QEMU instances before running this smoke test.' }

    $process = [Diagnostics.Process]::Start($info)
    $window = Wait-For 'the temporary project startup editor' { Find-EditorWindow $process 'layout.arcticui' }
    Invoke-Button $process $window ('Za' + [char]0x017E + 'eni projekt')
    Wait-For 'QMP confirmation that the guest started' {
        (Read-ControlText $process $window $timelineName).Contains('query-status returned running')
    } | Out-Null
    $guests = @(Get-QemuProcesses)
    if ($guests.Count -ne 1 -or !(Test-OwnedQemu $guests[0] $process)) {
        throw 'Expected exactly one QEMU process owned by the smoke IDE.'
    }
    $guest = $guests[0]
    Assert-QemuConfiguration $guest
    $kernel = Get-QemuOption ([ArcticCIdeSmokeSupport.QemuControlArguments]::Split($guest.CommandLine)) '-kernel'
    $kernelHash = (Get-FileHash -LiteralPath $kernel -Algorithm SHA256).Hash
    Wait-For 'the actual build hash in the timeline' {
        $text = Read-ControlText $process $window $timelineName
        $text.Contains('SHA-256') -and $text -imatch [Regex]::Escape($kernelHash)
    } | Out-Null
    $diskMode = if ($TemporaryStorage) { 'with a temporary 1 MiB ArcticFS disk' } else { 'without disks' }
    Write-Output "PASS Sole guest PID $($guest.ProcessId) used 32 MB, one TCG vCPU and a private QMP channel $diskMode."
    if ($MissingGuestReady) {
        Wait-ForPreviewState $process $window 'Napaka pri predogledu'
        $trace = Read-ControlText $process $window $timelineName
        if (!$trace.Contains("did not receive 'GUI ready' within 20 s") -or $trace.Contains('serijski izpis gosta  '+ [char]0x00B7 + '  GUI ready')) {
            throw "The readiness timeout is missing or reported alongside a ready guest.`n$trace"
        }
        Write-Output 'PASS A live guest waiting on serial input reached the 20 s readiness deadline and reported failure.'
    } else {
        Test-PreviewCommands $process $window $guest $screenshot
        Write-Output 'PASS The boot timeline recorded the actual kernel SHA-256, QMP status and guest serial GUI ready.'
    }
    Wait-For 'QEMU to exit' { @(Get-QemuProcesses).Count -eq 0 } | Out-Null
    Wait-ForButtonState $window 'Premor' $false
    Wait-ForButtonState $window 'Nadaljuj' $false
    Wait-ForButtonState $window 'Zajemi PNG' $false
    Write-Output 'PASS The owned QEMU closed and the preview controls were disabled.'
    $native::Close($process.Id, $window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
        if (!$process.HasExited) { $null = $process.CloseMainWindow(); $null = $process.WaitForExit(5000) }
        foreach ($candidate in @(Get-QemuProcesses)) {
            if (Test-OwnedQemu $candidate $process) {
                Stop-Process -Id $candidate.ProcessId -Force -ErrorAction SilentlyContinue
            }
        }
        if (!$process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
        $process.Dispose()
    }
    if ($passed) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine [IO.Path]::GetDirectoryName($scratch) -or
            ([IO.File]::GetAttributes($resolvedScratch) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The smoke workspace resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    } else {
        Write-Warning "Smoke fixtures kept at $scratch"
    }
}
