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
    [switch] $KeepEvidence,
    [switch] $VerifyOtherOutcomes
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $forward = @()
    if ($KeepEvidence) { $forward += '-KeepEvidence' }
    if ($VerifyOtherOutcomes) { $forward += '-VerifyOtherOutcomes' }
    & $windowsPowerShell -NoProfile -ExecutionPolicy Bypass -STA -File $PSCommandPath `
        -IdePath (Resolve-Path -LiteralPath $IdePath).ProviderPath `
        -QemuPath (Resolve-Path -LiteralPath $QemuPath).ProviderPath `
        -ToolchainDirectory (Resolve-Path -LiteralPath $ToolchainDirectory).ProviderPath -TimeoutSeconds $TimeoutSeconds @forward
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')

function Get-QemuProcesses {
    Get-CimInstance Win32_Process -Filter "Name LIKE 'qemu-system-%' OR Name LIKE 'qemu-kvm%'"
}

function Test-Within([string] $Directory, [string] $Path) {
    $Path -and [IO.Path]::IsPathRooted($Path) -and
        [IO.Path]::GetFullPath($Path).StartsWith($Directory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Start-DiagnosticsEditor([string] $State, [string] $Emulator) {
    $info = [Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $project
    $info.Arguments = '"' + $project + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $State
    $info.EnvironmentVariables['TEMP'] = $work
    $info.EnvironmentVariables['TMP'] = $work
    $info.EnvironmentVariables['PATH'] = $ToolchainDirectory + ';' + $info.EnvironmentVariables['PATH']
    $info.EnvironmentVariables['ARCTICC_GCC'] = Join-Path $ToolchainDirectory 'gcc.exe'
    $info.EnvironmentVariables['ARCTICC_GDB'] = Join-Path $ToolchainDirectory 'gdb.exe'
    $info.EnvironmentVariables['ARCTICC_QEMU'] = $Emulator
    return [Diagnostics.Process]::Start($info)
}

function Stop-DiagnosticsEditor($Editor) {
    if (!$Editor.HasExited) { $Editor.Kill(); $null = $Editor.WaitForExit(5000) }
    foreach ($guest in @(Get-QemuProcesses | Where-Object {
        $_.ParentProcessId -eq $Editor.Id -and $_.ExecutablePath -ieq $qemu -and $_.CommandLine -and
            $_.CommandLine.IndexOf($work, [StringComparison]::OrdinalIgnoreCase) -ge 0
    })) {
        $owned = Get-Process -Id $guest.ProcessId -ErrorAction SilentlyContinue
        if ($owned -and [Math]::Abs(($owned.StartTime - [DateTime]$guest.CreationDate).TotalMilliseconds) -lt 1000) {
            try { $owned.Kill(); $null = $owned.WaitForExit(5000) } catch [InvalidOperationException] { }
            finally { $owned.Dispose() }
        }
    }
    $Editor.Dispose()
}

function Read-DiagnosticsField($Editor, $Dialog, [string] $Name) {
    $condition = [Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name)
    $field = $Dialog.FindFirst($scope::Descendants, $condition)
    if ($field -and !$field.Current.IsOffscreen -and $field.Current.NativeWindowHandle) {
        return $native::Read($Editor.Id, $field.Current.NativeWindowHandle)
    }
}

function Get-CommandOptions([string[]] $Arguments, [string] $Name) {
    for ($i = 0; $i -lt $Arguments.Length - 1; $i++) {
        if ($Arguments[$i] -ceq $Name) { $Arguments[$i + 1] }
    }
}

function Assert-IsolatedLaunch([string[]] $Arguments) {
    foreach ($option in @(@('-machine', 'pc,accel=tcg'), @('-m', '32M'), @('-smp', '1'), @('-nic', 'none'),
            @('-monitor', 'none'), @('-display', 'none'), @('-qmp', 'stdio'), @('-serial', 'file:serial.log'))) {
        $actual = @(Get-CommandOptions $Arguments $option[0])
        if ($actual.Count -ne 1 -or $actual[0] -cne $option[1]) { throw "Unexpected QEMU option '$($option -join ' ')'." }
    }
    $forbidden = '^-{1,2}(M|accel|drive|blockdev|hd[a-d]|fd[a-b]|cdrom|pflash|snapshot|net|netdev|enable-kvm|' +
        'gdb|s|virtfs|fsdev|readconfig|bios|usb|usbdevice|nested|object|chardev|incoming|cpu)(?:=|$)'
    if ('-nodefaults' -cnotin $Arguments -or '-no-user-config' -cnotin $Arguments -or
        @($Arguments | Where-Object { $_ -cmatch $forbidden }).Count -ne 0) {
        throw 'QEMU did not use the isolated diskless diagnostics configuration.'
    }
    $kernel = @(Get-CommandOptions $Arguments '-kernel')
    if ($kernel.Count -ne 1 -or !(Test-Within $work $kernel[0])) { throw 'QEMU used a kernel outside the smoke workspace.' }
    foreach ($device in @(Get-CommandOptions $Arguments '-device')) {
        if ($device -cnotmatch '^VGA(?:,xres=[0-9]+,yres=[0-9]+)?$') { throw "Unexpected emulated device '$device'." }
    }
}

function Assert-EvidenceHash([string] $File, [string] $Expected) {
    $item = Get-Item -LiteralPath $File
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $Expected -cnotmatch '^[A-F0-9]{64}$' -or (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -cne $Expected) {
        throw "The stored diagnostics hash did not match '$($item.Name)'."
    }
}

function Assert-FaultReport([string] $Path) {
    $bundle = [IO.Path]::GetDirectoryName($Path)
    $report = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $evidence = $report.evidence
    $fault = $evidence.fault
    if ($report.schemaVersion -ne 1 -or $evidence.outcome -cne 'GuestFault' -or !$fault -or
        $fault.vector -ne 6 -or $fault.errorCode -ne 0 -or $fault.instructionPointer -lt 0x00100000 -or
        $fault.stackPointer -lt 0x00100000 -or ($fault.flags -band 2) -eq 0) {
        throw 'The report did not contain a valid x86 exception 6 frame.'
    }
    if ($evidence.processId -le 0 -or !$evidence.startTimeUtc -or !$evidence.exitTimeUtc -or
        [DateTimeOffset]$evidence.exitTimeUtc -lt [DateTimeOffset]$evidence.startTimeUtc -or $evidence.serialTruncated) {
        throw 'The report did not prove that the owned QEMU exited with complete serial evidence.'
    }
    Assert-IsolatedLaunch $evidence.launchArguments

    $kernelPath = Join-Path $bundle 'kernel.bin'
    $symbolPath = Join-Path $bundle 'kernel.symbols.elf'
    $serialPath = Join-Path $bundle 'serial.log'
    Assert-EvidenceHash $kernelPath $report.imageSha256
    Assert-EvidenceHash $symbolPath $report.symbolSha256
    Assert-EvidenceHash $serialPath $report.serialSha256
    for ($i = 0; $i -lt $report.sources.Count; $i++) {
        $source = $report.sources[$i]
        Assert-EvidenceHash (Join-Path $bundle ('source-{0:D4}.arcticc' -f ($i + 1))) $source.sha256
    }
    $faultFile = Join-Path $project 'fault.arcticc'
    $faultSource = @($report.sources | Where-Object { $_.path -ieq $faultFile })
    if ($faultSource.Count -ne 1) { throw 'The report did not contain the imported fault source.' }
    Assert-EvidenceHash $faultFile $faultSource[0].sha256

    $kernel = [IO.File]::ReadAllBytes($kernelPath)
    if ($kernel.Length -lt 32 -or [BitConverter]::ToUInt32($kernel, 0) -ne 0x1BADB002) { throw 'The report does not contain a raw Multiboot image.' }
    $instruction = [long]$fault.instructionPointer - [long][BitConverter]::ToUInt32($kernel, 12)
    if ($instruction -lt 0 -or ($instruction + 1) -ge $kernel.Length -or $kernel[$instruction] -ne 0x0F -or $kernel[$instruction + 1] -ne 0x0B) {
        throw 'The faulting EIP did not address a real UD2 instruction in the exact boot image.'
    }
    $serialLines = [IO.File]::ReadAllText($serialPath, $utf8) -split '\r?\n'
    $faultWire = 'ACFAULT1 6 {0:X8} {1:X8} {2:X8} {3:X8}' -f [uint32]$fault.errorCode,
        [uint32]$fault.instructionPointer, [uint32]$fault.stackPointer, [uint32]$fault.flags
    if (@($serialLines | Where-Object { $_ -ieq $faultWire }).Count -ne 1) {
        throw 'The structured fault frame did not match the retained serial bytes.'
    }
    $requiredLogs = @(
        @('Info', 'boot', 'Starting kernel diagnostics sample'),
        @('Warn', 'probe', 'Entering test fault'),
        @('Error', 'probe', 'Requested test fault')
    )
    foreach ($expected in $requiredLogs) {
        $records = @($evidence.logs | Where-Object {
            $_.level -ceq $expected[0] -and $_.category -ceq $expected[1] -and $_.message -ceq $expected[2]
        })
        if ($records.Count -ne 1 -or $null -eq $records[0].guestTicks -or $records[0].guestTicks -lt 0) {
            throw "Missing structured guest log '$($expected[2])'."
        }
        $categoryHex = [BitConverter]::ToString($utf8.GetBytes($expected[1])).Replace('-', '')
        $messageHex = [BitConverter]::ToString($utf8.GetBytes($expected[2])).Replace('-', '')
        $logWire = 'ACLOG1 {0} {1} {2} {3}' -f $records[0].guestTicks, $expected[0].ToUpperInvariant(), $categoryHex, $messageHex
        if (@($serialLines | Where-Object { $_ -ieq $logWire }).Count -ne 1) {
            throw "The stored log '$($expected[2])' did not match the retained serial bytes."
        }
    }
    return $report
}

function Show-Diagnostics($Editor, $Window) {
    Invoke-Button $Editor $Window $diagnosticsTitle
    return Wait-For 'the diagnostics dialog' { Find-Window $Editor $diagnosticsTitle }
}

function Assert-OtherOutcome([string] $Expected, [string] $ExpectedStatus) {
    if (@(Get-QemuProcesses).Count) { throw 'Another QEMU is running before the outcome test.' }
    $state = [IO.Directory]::CreateDirectory((Join-Path $scratch ('outcome-' + $Expected))).FullName
    $editor = Start-DiagnosticsEditor $state $qemu
    try {
        $window = Wait-For 'the quiet diagnostic fixture' { Find-EditorWindow $editor 'main.arcticc' }
        $dialog = Show-Diagnostics $editor $window
        Invoke-Button $editor $dialog $runButton
        if ($Expected -eq 'EmulatorExited') {
            Wait-For 'a guest log before stopping the test QEMU' {
                (Read-DiagnosticsField $editor $dialog $detailsField).Contains('Waiting in diagnostic outcome test')
            } | Out-Null
            $guests = @(Get-QemuProcesses)
            if ($guests.Count -ne 1 -or $guests[0].ParentProcessId -ne $editor.Id -or
                $guests[0].ExecutablePath -ine $qemu -or !($guests[0].CommandLine.Contains($work))) {
                throw 'Refusing to stop a process outside the owned diagnostic fixture.'
            }
            $guest = Get-Process -Id $guests[0].ProcessId
            try { $guest.Kill(); $guest.WaitForExit(5000) | Out-Null }
            finally { $guest.Dispose() }
        }
        $path = Wait-For "the $Expected report" {
            $result = Read-DiagnosticsField $editor $dialog $reportField
            if ((Test-Within $state $result) -and [IO.File]::Exists($result)) { $result }
        }
        $details = Read-DiagnosticsField $editor $dialog $detailsField
        $observed = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($observed.evidence.outcome -cne $Expected -or $null -ne $observed.evidence.fault -or
            !$details.Contains($ExpectedStatus) -or @(Get-QemuProcesses).Count) {
            throw "Unexpected diagnostic outcome for $Expected.`n$details"
        }
        Assert-IsolatedLaunch $observed.evidence.launchArguments
        Wait-ForButtonState $dialog $sourceButton $false
        Write-Output "PASS $Expected had a distinct IDE status and durable fault-free report."
    } finally { Stop-DiagnosticsEditor $editor }
}

function Open-DiagnosticsReport($Editor, $Dialog, [string] $Path) {
    Invoke-Button $Editor $Dialog $openButton
    Open-PickerPath $Editor $openTitle $Path
}

function Copy-DiagnosticsBundle([string] $Source, [string] $Destination) {
    [IO.Directory]::CreateDirectory($Destination) | Out-Null
    foreach ($entry in Get-ChildItem -LiteralPath $Source -File) {
        [IO.File]::Copy($entry.FullName, (Join-Path $Destination $entry.Name), $false)
    }
    return Join-Path $Destination 'report.json'
}

function Test-FaultSelection($Editor, [long] $Handle) {
    $panicText = 'log.panic("probe", "Requested test fault");'
    $text = $native::Read($Editor.Id, $Handle)
    $target = $text.IndexOf($panicText, [StringComparison]::Ordinal)
    if ($target -lt 0 -or ($text.Substring(0, $target) -split "`n").Count -ne 5) { return $false }
    $lineStart = $text.LastIndexOf("`n", $target) + 1
    $selection = $native::Selection($Editor.Id, $Handle)
    return $selection[0] -ge $lineStart -and $selection[0] -lt ($target + $panicText.Length)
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
$ToolchainDirectory = (Resolve-Path -LiteralPath $ToolchainDirectory).ProviderPath
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-kernel-diagnostics-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'freestanding diagnostics'
$work = Join-Path $scratch 'vm work'
$captureState = Join-Path $scratch 'capture state'
$reopenState = Join-Path $scratch 'reopen state'
$fixture = Join-Path $PSScriptRoot '..\Examples\freestanding-diagnostics'
$diagnosticsTitle = 'Diagnostika jedra'
$runButton = 'Za' + [char]0x017E + 'eni diagnostiko'
$openButton = 'Odpri poro' + [char]0x010D + 'ilo'
$openTitle = $openButton + ' diagnostike'
$reportField = 'Pot poro' + [char]0x010D + 'ila'
$detailsField = 'Podrobnosti diagnostike'
$sourceButton = 'Odpri izvorno vrstico'
$process = $null
$saved = $null
$passed = $false

try {
    if (@(Get-QemuProcesses).Count) { throw 'Close existing QEMU instances before running this smoke test.' }
    foreach ($directory in @($project, $work, $captureState, $reopenState)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    foreach ($name in @('arcticc.json', 'main.arcticc', 'fault.arcticc')) {
        [IO.File]::Copy((Join-Path $fixture $name), (Join-Path $project $name), $false)
    }

    $process = Start-DiagnosticsEditor $captureState $qemu
    $window = Wait-For 'the diskless diagnostics project' { Find-EditorWindow $process 'main.arcticc' }
    $dialog = Show-Diagnostics $process $window
    Invoke-Button $process $dialog $runButton
    $observedGuests = [Collections.Generic.HashSet[int]]::new()
    $saved = Wait-For 'the saved diagnostics report path' {
        $running = @(Get-Process -Name 'qemu-system-*','qemu-kvm*' -ErrorAction SilentlyContinue)
        if ($running.Count -gt 1) { throw 'More than one QEMU was visible during diagnostics.' }
        foreach ($guest in $running) { $null = $observedGuests.Add($guest.Id) }
        if ((Read-DiagnosticsField $process $dialog 'Stanje diagnostike') -ceq 'Diagnostika ni uspela.') {
            throw ('IDE diagnostics failed: ' + (Read-DiagnosticsField $process $dialog $detailsField))
        }
        $path = Read-DiagnosticsField $process $dialog $reportField
        if ((Test-Within $captureState $path) -and [IO.Path]::GetFileName($path) -ceq 'report.json' -and [IO.File]::Exists($path)) { $path }
    }
    $report = Assert-FaultReport $saved
    if ($observedGuests.Count -gt 1 -or ($observedGuests.Count -eq 1 -and !$observedGuests.Contains([int]$report.evidence.processId))) {
        throw 'Observed QEMU PIDs did not match the sole launch stored in the report.'
    }
    if (@(Get-QemuProcesses).Count) { throw 'QEMU was still running after the report was saved.' }
    Write-Output "PASS A real x86 #UD at a UD2 instruction produced a report from diskless QEMU PID $($report.evidence.processId). The hashes, registers, and structured serial logs agree."

    $native::Close($process.Id, $dialog.Current.NativeWindowHandle)
    Wait-For 'the capture dialog to close' { $null -eq (Find-Window $process $diagnosticsTitle) } | Out-Null
    $native::Close($process.Id, $window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The capture IDE did not close normally.' }
    $process.Dispose()
    $process = $null

    $bundle = [IO.Path]::GetDirectoryName($saved)
    $portable = Copy-DiagnosticsBundle $bundle (Join-Path $scratch 'portable report')
    $corrupt = Copy-DiagnosticsBundle $bundle (Join-Path $scratch 'damaged report')
    $badSymbols = Join-Path ([IO.Path]::GetDirectoryName($corrupt)) 'kernel.symbols.elf'
    $badBytes = [IO.File]::ReadAllBytes($badSymbols)
    $badBytes[$badBytes.Length - 1] = $badBytes[$badBytes.Length - 1] -bxor 1
    [IO.File]::WriteAllBytes($badSymbols, $badBytes)

    $process = Start-DiagnosticsEditor $reopenState (Join-Path $scratch 'unavailable-qemu.exe')
    $window = Wait-For 'the freshly opened IDE project' { Find-EditorWindow $process 'main.arcticc' }
    $dialog = Show-Diagnostics $process $window
    Open-DiagnosticsReport $process $dialog $corrupt
    Wait-For 'an explicit corrupted-evidence diagnostic' {
        (Read-DiagnosticsField $process $dialog $detailsField) -match '(?i)sha-?256|hash|does not match|do not match|kontrolna|neveljavn|ujem|po.s.kod'
    } | Out-Null
    Wait-ForButtonState $dialog $sourceButton $false
    Write-Output 'PASS A portable report with changed ELF symbols did not permit source navigation.'

    Open-DiagnosticsReport $process $dialog $portable
    Wait-For 'the verified fault in the relocated report' {
        $details = Read-DiagnosticsField $process $dialog $detailsField
        $details -and $details.Contains('Izjema jedra') -and $details.Contains('#UD') -and $details.Contains('fault.arcticc:5')
    } | Out-Null
    Invoke-Button $process $dialog $sourceButton
    $location = Wait-For 'source navigation to the panic line in the imported fault module' {
        $editorWindow = Find-EditorWindow $process 'fault.arcticc'
        if (!$editorWindow) { return }
        $source = Find-TextControl $process $editorWindow 'Requested test fault'
        if ($source -and (Test-FaultSelection $process $source.Current.NativeWindowHandle)) { $editorWindow }
    }
    if (@(Get-QemuProcesses).Count) { throw 'Reopening and navigating the diagnostics report launched QEMU.' }
    Write-Output 'PASS A fresh IDE reopened the relocated report after QEMU exited and selected the exact fault.arcticc:5 source line.'

    $fixtureFault = Join-Path $project 'fault.arcticc'
    [IO.File]::WriteAllText($fixtureFault, "`n" + [IO.File]::ReadAllText($fixtureFault, $utf8), $utf8)
    $dialog = Show-Diagnostics $process $location
    Open-DiagnosticsReport $process $dialog $portable
    Invoke-Button $process $dialog $sourceButton
    $archivedTitle = 'Zajeta izvorna koda ' + [char]0x00B7 + ' fault.arcticc:5'
    $archived = Wait-For 'the archived source because the project source changed' { Find-Window $process $archivedTitle }
    Wait-For 'the original panic line in the archived source' {
        $field = Find-TextControl $process $archived 'Requested test fault'
        $field -and $field.Current.NativeWindowHandle -and (Test-FaultSelection $process $field.Current.NativeWindowHandle)
    } | Out-Null
    $native::Close($process.Id, $archived.Current.NativeWindowHandle)
    Wait-For 'the archived source window to close' { $null -eq (Find-Window $process $archivedTitle) } | Out-Null
    if (@(Get-QemuProcesses).Count) { throw 'Archived-source navigation launched QEMU.' }
    Write-Output 'PASS After the project source changed, the IDE still selected line 5 from the original captured build.'

    $native::Close($process.Id, $location.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The reopened IDE did not close normally.' }
    if ($VerifyOtherOutcomes) {
        $quietSource = 'import "std:log"; log.info("boot", "Waiting in diagnostic outcome test"); readChar();'
        [IO.File]::WriteAllText((Join-Path $project 'main.arcticc'), $quietSource, $utf8)
        Assert-OtherOutcome 'TimedOut' ('Iztek ' + [char]0x010D + 'asa')
        Assert-OtherOutcome 'EmulatorExited' ('QEMU se je kon' + [char]0x010D + 'al')
    }
    $passed = $true
} finally {
    if ($process) { Stop-DiagnosticsEditor $process }
    if ($passed -and !$KeepEvidence) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine [IO.Path]::GetDirectoryName($scratch) -or
            ([IO.File]::GetAttributes($resolvedScratch) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The diagnostics smoke workspace resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    } elseif ($saved -and $passed) {
        Write-Output "Evidence report: $saved"
    } elseif (!$passed -and [IO.Directory]::Exists($scratch)) {
        Write-Warning "Smoke fixtures and any captured report kept at $scratch"
    }
}
