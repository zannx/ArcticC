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

function Set-ImageFields([byte[]] $Buffer, [hashtable] $Fields, [int] $ByteWidth = 4) {
    foreach ($entry in $Fields.GetEnumerator()) {
        [uint32]$value = $entry.Value
        for ($index = 0; $index -lt $ByteWidth; $index++) {
            $Buffer[[int]$entry.Key + $index] = [byte](($value -shr (8 * $index)) -band 255)
        }
    }
}

function New-BootImageFixtures([string] $Raw, [string] $Elf, [string] $Damaged) {
    $magic = 0x1BADB002
    $hardwareFlags = 0x00010007
    $rawBytes = [byte[]]::new(512)
    # Flat Multiboot v1 image with the same graphics request and implicit end addresses as the ArcticC hardware export.
    Set-ImageFields $rawBytes @{
        0 = $magic; 4 = $hardwareFlags; 8 = (4294967296L - $magic - $hardwareFlags)
        12 = 0x00100000; 16 = 0x00100000; 28 = 0x00100040
        32 = 0; 36 = 1024; 40 = 768; 44 = 32
    }
    $rawBytes[64] = 0xF4
    [IO.File]::WriteAllBytes($Raw, $rawBytes)

    $elfBytes = [byte[]]::new(4608)
    [byte[]] $elfIdent = @(0x7F, 0x45, 0x4C, 0x46, 1, 1, 1)
    [Array]::Copy($elfIdent, $elfBytes, $elfIdent.Length)
    Set-ImageFields $elfBytes @{16 = 2; 18 = 3; 40 = 52; 42 = 32; 44 = 1} 2
    # One ELF32/i386 PT_LOAD at file offset 4096. Its Multiboot header defers to the ELF load segment.
    Set-ImageFields $elfBytes @{
        20 = 1; 24 = 0x00102080; 28 = 52
        52 = 1; 56 = 4096; 60 = 0x00102000; 64 = 0x00102000; 68 = 512; 72 = 512; 76 = 7; 80 = 4096
        4096 = $magic; 4104 = (4294967296L - $magic)
    }
    $elfBytes[4224] = 0xF4
    [IO.File]::WriteAllBytes($Elf, $elfBytes)

    $rawBytes[8] = $rawBytes[8] -bxor 1
    [IO.File]::WriteAllBytes($Damaged, $rawBytes)
}

function Read-InspectorField($Process, $Dialog, [string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name)
    $element = $Dialog.FindFirst($scope::Descendants, $condition)
    if ($null -eq $element -or $element.Current.IsOffscreen -or $element.Current.NativeWindowHandle -eq 0) { return }
    $value = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$value) -and !$value.Current.IsReadOnly) {
        throw "The '$Name' analyzer output is editable."
    }
    return $native::Read($Process.Id, $element.Current.NativeWindowHandle)
}

function Wait-ForInspectorText($Process, $Dialog, [string] $Field, [string[]] $Expected, [string[]] $Patterns = @()) {
    return Wait-For "'$Field' to show $($Expected -join ', ')" {
        $readout = Read-InspectorField $Process $Dialog $Field
        if ([string]::IsNullOrWhiteSpace($readout)) { return }
        foreach ($text in $Expected) { if (!$readout.Contains($text)) { return } }
        foreach ($pattern in $Patterns) { if ($readout -notmatch $pattern) { return } }
        $readout
    }
}

function Open-ImageInAnalyzer($Process, $Dialog, [string] $Picker, [string] $Path) {
    Invoke-Button $Process $Dialog $Picker
    Open-PickerPath $Process $Picker $Path
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-boot-inspector-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'freestanding project'
$source = Join-Path $project 'src'
$profileState = Join-Path $scratch 'state'
$images = Join-Path $scratch 'boot images'
$raw = Join-Path $images 'raw hardware.bin'
$elf = Join-Path $images 'alternate elf.elf'
$damaged = Join-Path $images 'invalid checksum.bin'
$analyzerTitle = 'Analizator zagonskih slik'
$openFirst = 'Odpri prvo sliko'
$openSecond = 'Odpri drugo sliko'
$firstField = 'Rezultat prve slike'
$secondField = 'Rezultat druge slike'
$comparisonField = 'Primerjava slik'
$equalSha = 'SHA-256: enak'
$differentSha = 'SHA-256: razli' + [char]0x010D + 'en'
$process = $null
$passed = $false

try {
    foreach ($directory in @($source, $profileState, $images)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"target":"freestanding","dependencies":{}}', $utf8)
    [IO.File]::WriteAllText((Join-Path $source 'main.arcticc'), 'print("BOOT_IMAGE_INSPECTOR_SMOKE");', $utf8)
    New-BootImageFixtures $raw $elf $damaged
    $rawSha = (Get-FileHash -LiteralPath $raw -Algorithm SHA256).Hash
    $elfSha = (Get-FileHash -LiteralPath $elf -Algorithm SHA256).Hash
    $damagedSha = (Get-FileHash -LiteralPath $damaged -Algorithm SHA256).Hash

    $process = Start-Editor $exe $project $profileState ''
    $window = Wait-For 'the freestanding project startup tab' { Find-EditorWindow $process 'main.arcticc' }
    Invoke-Button $process $window $analyzerTitle
    $dialog = Wait-For 'the boot image analyzer' { Find-Window $process $analyzerTitle }

    Open-ImageInAnalyzer $process $dialog $openFirst $raw
    $times = [char]0x00D7
    $framePattern = "1024\s*[x$times,]\s*768[^\r\n]*\b32\b"
    Wait-ForInspectorText $process $dialog $firstField @('Multiboot v1 (.bin)', '0x00100040', '0x00100000', '0x00100200', $rawSha) @(
        '(?m)Velikost[^\r\n]*\b512\b', $framePattern
    ) | Out-Null
    Write-Output 'PASS Raw .bin reports Multiboot, file size, load and entry addresses, framebuffer request and exact SHA-256.'

    Open-ImageInAnalyzer $process $dialog $openSecond $raw
    Wait-ForInspectorText $process $dialog $secondField @('Multiboot v1 (.bin)', $rawSha) | Out-Null
    Wait-ForInspectorText $process $dialog $comparisonField @($equalSha, 'Razlika velikosti') @(
        '(?m)Razlika velikosti[^\r\n]*\b0\b'
    ) | Out-Null

    Open-ImageInAnalyzer $process $dialog $openSecond $elf
    Wait-ForInspectorText $process $dialog $secondField @('Multiboot v1 / ELF32 (.elf)', '0x00102080', '0x00102000', '0x00102200', '0x00001000', $elfSha) @(
        '(?m)Velikost[^\r\n]*\b4(?:[.,\s]\s*)?608\b'
    ) | Out-Null
    Wait-ForInspectorText $process $dialog $comparisonField @(
        $differentSha, 'Razlika velikosti', 'Multiboot v1 (.bin)', 'Multiboot v1 / ELF32 (.elf)', '0x00100040', '0x00102080'
    ) @(
        '(?m)Razlika velikosti[^\r\n]*\b4(?:[.,\s]\s*)?096\b'
    ) | Out-Null
    Write-Output 'PASS The analyzer reports ELF32 addresses and exact SHA-256, and distinguishes the identical pair from a different format and size.'

    Open-ImageInAnalyzer $process $dialog $openSecond $damaged
    Wait-ForInspectorText $process $dialog $secondField @('Slika ni veljavna') @(
        '(?i)checksum|kontrolna\s+vsota|multiboot'
    ) | Out-Null
    Wait-ForInspectorText $process $dialog $firstField @('Multiboot v1 (.bin)', $rawSha) | Out-Null
    Wait-ForInspectorText $process $dialog $comparisonField @('Za primerjavo izberi dve veljavni sliki.') | Out-Null
    if ((Get-FileHash -LiteralPath $raw -Algorithm SHA256).Hash -cne $rawSha -or
        (Get-FileHash -LiteralPath $elf -Algorithm SHA256).Hash -cne $elfSha -or
        (Get-FileHash -LiteralPath $damaged -Algorithm SHA256).Hash -cne $damagedSha) {
        throw 'Analysis modified an input image.'
    }
    Write-Output 'PASS A damaged Multiboot checksum clears the stale comparison, leaves the first result visible and preserves all input bytes.'

    $native::Close($process.Id, $dialog.Current.NativeWindowHandle)
    Wait-For 'the analyzer dialog to close' { $null -eq (Find-Window $process $analyzerTitle) } | Out-Null
    $native::Close($process.Id, $window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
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
