#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [Parameter(Mandatory = $true)]
    [string] $QemuPath,
    [string] $ToolchainDirectory = 'C:\msys64\ucrt64\bin',
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 45,
    [switch] $KeepEvidence
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $forward = @()
    if ($KeepEvidence) { $forward += '-KeepEvidence' }
    & $windowsPowerShell -NoProfile -ExecutionPolicy Bypass -STA -File $PSCommandPath `
        -IdePath (Resolve-Path -LiteralPath $IdePath).ProviderPath `
        -QemuPath (Resolve-Path -LiteralPath $QemuPath).ProviderPath `
        -ToolchainDirectory (Resolve-Path -LiteralPath $ToolchainDirectory).ProviderPath -TimeoutSeconds $TimeoutSeconds @forward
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
    public static class QemuScenarioArguments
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

function Get-CommandOptions([string[]] $Arguments, [string] $Name) {
    for ($i = 0; $i -lt $Arguments.Length - 1; $i++) {
        if ($Arguments[$i] -ceq $Name) { $Arguments[$i + 1] }
    }
}

function Test-Within([string] $Directory, [string] $Path) {
    $Path -and [IO.Path]::IsPathRooted($Path) -and
        [IO.Path]::GetFullPath($Path).StartsWith($Directory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Find-OwnedGuestImage($Guest, $Editor) {
    if ($Guest.ParentProcessId -ne $Editor.Id -or $Guest.ExecutablePath -ine $qemu -or !$Guest.CommandLine) { return }
    $parsedArguments = [ArcticCIdeSmokeSupport.QemuScenarioArguments]::Split($Guest.CommandLine)
    $kernel = @(Get-CommandOptions $parsedArguments '-kernel')
    if ($kernel.Count -eq 1 -and (Test-Within $work $kernel[0]) -and [IO.Path]::GetFileName($kernel[0]) -ceq 'preview.bin') {
        return $kernel[0]
    }
}

function Get-VerifiedLaunchPaths([string[]] $Arguments) {
    foreach ($option in @(@('-machine', 'pc,accel=tcg'), @('-m', '32M'), @('-smp', '1'), @('-nic', 'none'),
            @('-monitor', 'none'), @('-display', 'none'), @('-qmp', 'stdio'))) {
        $actual = @(Get-CommandOptions $Arguments $option[0])
        if ($actual.Count -ne 1 -or $actual[0] -cne $option[1]) { throw "Unexpected QEMU option '$($option -join ' ')'." }
    }
    if ('-nodefaults' -cnotin $Arguments -or '-no-user-config' -cnotin $Arguments -or
        @($Arguments | Where-Object { $_ -cmatch '^-(accel|drive|hd[a-d]|fd[a-b]|cdrom|net|netdev|enable-kvm|gdb|s|virtfs|fsdev|readconfig)$' }).Count -ne 0) {
        throw 'QEMU did not use the isolated scenario configuration.'
    }
    $block = @(Get-CommandOptions $Arguments '-blockdev' | ForEach-Object { ConvertFrom-Json -InputObject $_ })
    if ($block.Count -ne 2 -or $block[0].driver -cne 'file' -or $block[1].driver -cne 'raw' -or
        $block[1].file -cne $block[0].'node-name') {
        throw 'QEMU did not attach exactly the temporary ArcticFS image.'
    }
    $disk = $block[0].filename
    $kernel = @(Get-CommandOptions $Arguments '-kernel')
    if ($kernel.Count -ne 1 -or !(Test-Within $work $kernel[0]) -or [IO.Path]::GetFileName($kernel[0]) -cne 'preview.bin' -or
        !(Test-Within $work $disk) -or [IO.Path]::GetFileName($disk) -cne 'scenario-storage.img' -or
        [IO.Path]::GetDirectoryName($disk) -ine [IO.Path]::GetDirectoryName($kernel[0])) {
        throw 'QEMU did not boot the temporary kernel and ArcticFS image from the same scratch directory.'
    }
    $devices = @(Get-CommandOptions $Arguments '-device')
    $diskDevice = 'ide-hd,drive=' + $block[1].'node-name' + ',bus=ide.0,unit=0'
    if ($devices.Count -ne 2 -or @($devices | Where-Object { $_ -cmatch '^VGA(?:,|$)' }).Count -ne 1 -or
        $diskDevice -cnotin $devices) {
        throw 'QEMU did not use just VGA and the expected temporary disk device.'
    }
    return [pscustomobject]@{ Kernel = $kernel[0]; Disk = $disk }
}

function Read-EvidencePath([string] $ReportDirectory, [string] $Relative) {
    if ([string]::IsNullOrWhiteSpace($Relative) -or [IO.Path]::GetFileName($Relative) -cne $Relative) {
        throw 'The report references evidence outside its directory.'
    }
    $file = Get-Item -LiteralPath (Join-Path $ReportDirectory $Relative)
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Scenario evidence is not a regular file.'
    }
    return $file.FullName
}

function Assert-Png([string] $Path) {
    $image = [Drawing.Image]::FromFile($Path)
    try {
        if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or $image.Width -ne 1024 -or $image.Height -ne 768) {
            throw 'The scenario screenshot is not the expected 1024 by 768 PNG.'
        }
    } finally { $image.Dispose() }
}

function Assert-SerialLines([byte[]] $Bytes, $Row, [string[]] $Expected) {
    $start = [int]$Row.serialStart
    $end = [int]$Row.serialEnd
    if ($null -eq $Row.serialStart -or $null -eq $Row.serialEnd -or $start -lt 0 -or $end -le $start -or $end -gt $Bytes.Length) {
        throw "Scenario '$($Row.name)' has an invalid serial byte range."
    }
    $text = $utf8.GetString($Bytes, $start, $end - $start) -replace ([string][char]0x1E + '[KMPQRU]'), ''
    $lines = @($text -split "`r?`n")
    $offset = 0
    foreach ($marker in $Expected) {
        $match = -1
        for ($i = $offset; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -ceq $marker) { $match = $i; break }
        }
        if ($match -eq -1) { throw "Missing exact serial line '$marker' in scenario '$($Row.name)'." }
        $offset = $match + 1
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
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-os-scenario-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'freestanding project'
$work = Join-Path $scratch 'vm work'
$state = Join-Path $scratch 'state'
$fixture = Join-Path $PSScriptRoot '..\Examples\freestanding-os-tests'
$runScenarios = 'Za' + [char]0x017E + 'eni preizkuse OS'
$folderTitle = 'Izberi mapo za poro' + [char]0x010D + 'ilo preizkusov OS'
$reportPrefix = 'Poro' + [char]0x010D + 'ilo preizkusov OS ' + [char]0x00B7 + ' '
$complete = 'Preizkusi OS kon' + [char]0x010D + 'ani ' + [char]0x00B7 + ' uspe' + [char]0x0161 + 'ni 3, neuspe' + [char]0x0161 + 'ni 0, presko' + [char]0x010D + 'eni 0'
$process = $null
$reportPath = $null
$passed = $false

try {
    foreach ($directory in @($project, $work, $state)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    foreach ($file in @('main.arcticc', 'layout.arcticui', 'arcticc.json', 'os-tests.json')) {
        [IO.File]::Copy((Join-Path $fixture $file), (Join-Path $project $file))
    }
    $scenario = Get-Content -LiteralPath (Join-Path $project 'os-tests.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $info = [Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $project
    $info.Arguments = '"' + $project + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $state
    $info.EnvironmentVariables['TMP'] = $work
    $info.EnvironmentVariables['TEMP'] = $work
    $info.EnvironmentVariables['ARCTICC_GCC'] = $gcc
    $info.EnvironmentVariables['ARCTICC_QEMU'] = $qemu
    $info.EnvironmentVariables['PATH'] = [IO.Path]::GetDirectoryName($gcc) + ';' + $info.EnvironmentVariables['PATH']
    if (@(Get-QemuProcesses).Count) { throw 'Close existing QEMU instances before running this smoke test.' }

    $process = [Diagnostics.Process]::Start($info)
    $window = Wait-For 'the temporary OS scenario project' { Find-EditorWindow $process 'layout.arcticui' }
    Invoke-Button $process $window $runScenarios
    $picker = Wait-For 'the OS evidence folder picker' { Find-Window $process $folderTitle }
    $selectFolder = Wait-For 'the folder selection button' {
        $condition = [System.Windows.Automation.PropertyCondition]::new($automation::AutomationIdProperty, '1')
        $button = $picker.FindAll($scope::Descendants, $condition) | Where-Object {
            $_.Current.NativeWindowHandle -ne 0 -and $_.Current.IsEnabled
        } | Select-Object -First 1
        if ($null -ne $button -and $button.Current.IsEnabled -and $button.Current.NativeWindowHandle -ne 0) { $button }
    }
    $native::Click($process.Id, $selectFolder.Current.NativeWindowHandle)

    $output = Wait-For 'the finished OS report' {
        $field = Find-TextControl $process $window $reportPrefix
        if ($null -ne $field) { $native::Read($process.Id, $field.Current.NativeWindowHandle) }
    }
    if (!$output.Contains($complete)) { throw "The IDE did not report all three cases passing.`n$output" }
    $pathLine = ($output -split "`r?`n") | Where-Object { $_.StartsWith($reportPrefix, [StringComparison]::Ordinal) } | Select-Object -First 1
    $reportPath = $pathLine.Substring($reportPrefix.Length)
    if (!(Test-Within $project $reportPath) -or [IO.Path]::GetFileName($reportPath) -cne 'report.json' -or
        $reportPath -ine (Read-EvidencePath ([IO.Path]::GetDirectoryName($reportPath)) 'report.json')) {
        throw 'The report is outside the chosen temporary project folder.'
    }
    $reportDirectory = [IO.Path]::GetDirectoryName($reportPath)
    $report = Get-Content -LiteralPath $reportPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($report.schemaVersion -ne 1 -or !$report.storage -or $report.cancelled -or $report.failure -or
        $report.boots.Count -ne 2 -or $report.cases.Count -ne $scenario.cases.Count) { throw 'Unexpected report summary.' }
    if ($report.imageSha256 -cnotmatch '^[0-9A-F]{64}$' -or !$output.Contains("Slika OS SHA-256 $($report.imageSha256)")) {
        throw 'The report and IDE output did not identify the same kernel hash.'
    }

    $serial = @{}
    $bootProcesses = @()
    for ($i = 0; $i -lt $report.boots.Count; $i++) {
        $boot = $report.boots[$i]
        $serialPath = Read-EvidencePath $reportDirectory $boot.serialPath
        [byte[]] $bytes = [IO.File]::ReadAllBytes($serialPath)
        if ($boot.exitCode -ne 0 -or !$boot.gracefulExit -or $boot.serialTruncated -or $boot.failure -or
            $boot.serialBytes -ne $bytes.Length -or $bytes.Length -eq 0) { throw "Invalid evidence for boot $($boot.index)." }
        if ($boot.index -ne ($i + 1) -or $boot.processId -le 0 -or !$boot.startTimeUtc -or !$boot.exitTimeUtc) {
            throw "Missing owned QEMU process evidence for boot $($boot.index)."
        }
        $paths = Get-VerifiedLaunchPaths $boot.arguments
        $startedAt = [DateTimeOffset]::Parse($boot.startTimeUtc, [Globalization.CultureInfo]::InvariantCulture)
        $exitedAt = [DateTimeOffset]::Parse($boot.exitTimeUtc, [Globalization.CultureInfo]::InvariantCulture)
        if ($exitedAt -lt $startedAt) { throw "Invalid QEMU process times for boot $($boot.index)." }
        $bootProcesses += [pscustomobject]@{
            ProcessId = $boot.processId; StartedAt = $startedAt; ExitedAt = $exitedAt; Kernel = $paths.Kernel; Disk = $paths.Disk
        }
        $serial.Add($boot.serialPath, $bytes)
    }
    for ($i = 0; $i -lt $scenario.cases.Count; $i++) {
        $expected = $scenario.cases[$i]
        $row = $report.cases[$i]
        if ($row.name -cne $expected.name -or $row.verdict -cne 'PASS' -or $row.failure -or
            !$output.Contains(('PASS ' + [char]0x00B7 + " $($expected.name)"))) { throw "Unexpected verdict for '$($expected.name)'." }
        Assert-SerialLines $serial[$row.serialPath] $row $expected.expectSerial
        if ($i -lt 2) { Assert-Png (Read-EvidencePath $reportDirectory $row.screenshotPath) }
        elseif ($row.screenshotPath) { throw 'The persistence case requested only serial evidence.' }
    }
    if ($report.cases[0].serialPath -cne $report.cases[1].serialPath -or
        $report.cases[1].serialPath -ceq $report.cases[2].serialPath) { throw 'Only the persistence case should restart the guest.' }
    Write-Output 'PASS The IDE and report agree on three successful scenarios, one kernel SHA-256, two exact serial logs and two valid screenshots.'

    if (@(Get-QemuProcesses).Count -ne 0) { throw 'A QEMU guest remained after completion.' }
    if ($bootProcesses[0].ProcessId -eq $bootProcesses[1].ProcessId -or $bootProcesses[0].ExitedAt -gt $bootProcesses[1].StartedAt -or
        $bootProcesses[0].Kernel -ine $bootProcesses[1].Kernel -or $bootProcesses[0].Disk -ine $bootProcesses[1].Disk -or
        [IO.File]::Exists($bootProcesses[0].Disk) -or @(Get-ChildItem -LiteralPath $project -Filter '*.img' -File).Count) {
        throw 'Kernel, temporary storage, or sequential QEMU process evidence did not match.'
    }
    Write-Output "PASS QEMU PIDs $($bootProcesses[0].ProcessId) and $($bootProcesses[1].ProcessId) ran one at a time with 32 MB, one TCG vCPU and the same disposable ArcticFS disk. The guest recovered Hi 4 after reboot."

    $native::Close($process.Id, $window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
        if (!$process.HasExited) { $null = $process.CloseMainWindow(); $null = $process.WaitForExit(5000) }
        foreach ($candidate in @(Get-QemuProcesses)) {
            if (Find-OwnedGuestImage $candidate $process) { Stop-Process -Id $candidate.ProcessId -Force -ErrorAction SilentlyContinue }
        }
        if (!$process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
        $process.Dispose()
    }
    if ($passed -and !$KeepEvidence) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine [IO.Path]::GetDirectoryName($scratch) -or
            ([IO.File]::GetAttributes($resolvedScratch) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The smoke workspace resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    } elseif ($passed) {
        Write-Output "Evidence report: $reportPath"
    } else {
        Write-Warning "Smoke fixtures and any report kept at $scratch"
    }
}
