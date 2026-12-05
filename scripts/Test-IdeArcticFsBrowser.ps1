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
    $ide = (Resolve-Path -LiteralPath $IdePath).ProviderPath
    & $windowsPowerShell -NoProfile -STA -File $PSCommandPath -IdePath $ide -TimeoutSeconds $TimeoutSeconds
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')
Add-Type -TypeDefinition @'
using System;
using System.Text;

namespace ArcticCIdeSmokeSupport
{
    public static class ArcticFsFixture
    {
        public static byte[] NewImage(int version)
        {
            var image = new byte[1024 * 1024];
            Encoding.ASCII.GetBytes("ARCTICFS").CopyTo(image, 0);
            image[8] = (byte)version;
            if (version == 2)
                for (int slot = 1; slot <= 64; slot++)
                    Stamp(image, slot);
            return image;
        }

        public static void WriteRecord(byte[] image, int slot, byte kind, string path, byte[] payload)
        {
            int record = slot * 512;
            byte[] key = Encoding.UTF8.GetBytes(path);
            image[record] = kind;
            image[record + 1] = (byte)key.Length;
            image[record + 2] = (byte)payload.Length;
            image[record + 3] = (byte)(payload.Length >> 8);
            key.CopyTo(image, record + 16);
            payload.CopyTo(image, record + 80);
            if (image[8] == 2)
                Stamp(image, slot);
        }

        private static void Stamp(byte[] image, int slot)
        {
            int record = slot * 512;
            Array.Clear(image, record + 12, 4);
            uint crc = UInt32.MaxValue;
            for (int offset = record; offset < record + 512; offset++)
            {
                crc ^= image[offset];
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xEDB88320u : 0u);
            }
            BitConverter.GetBytes(~crc).CopyTo(image, record + 12);
        }
    }
}
'@

$browserName = 'Brskalnik ArcticFS'
$imageField = 'Podatki o sliki ArcticFS'
$recordField = 'Podatki o zapisu ArcticFS'
$exportField = 'Stanje izvoza ArcticFS'
$openPicker = 'Odpri sliko ArcticFS'
$exportPicker = 'Izvozi datoteko ArcticFS'

function Wait-ForBrowserText($Process, $Dialog, [string] $Field, [string[]] $Expected, $Type = $controlType::Edit) {
    Wait-For "'$Field' to include $($Expected -join ', ')" {
        $element = Find-Control $Dialog $Field $Type
        if ($null -eq $element -or $element.Current.IsOffscreen -or $element.Current.NativeWindowHandle -eq 0) { return }
        $value = $null
        if ($element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$value) -and !$value.Current.IsReadOnly) {
            throw "The '$Field' output is editable."
        }
        $readout = $native::Read($Process.Id, $element.Current.NativeWindowHandle)
        foreach ($expectedText in $Expected) {
            if (!$readout.Contains($expectedText)) { return }
        }
        $readout
    } | Out-Null
}

function Open-ArcticFsImage($Process, $Dialog, [string] $Path) {
    Invoke-Button $Process $Dialog 'Odpri sliko'
    Open-PickerPath $Process $openPicker $Path
}

function Find-CatalogItem($Catalog, [string] $Name) {
    Wait-For "catalog item '$Name'" { Find-Control $Catalog $Name ($controlType::TreeItem) }
}

function Select-CatalogItem($Item) {
    $selection = $Item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
}

function Save-WithDefaultName($Process, $Dialog) {
    Invoke-Button $Process $Dialog 'Izvozi datoteko'
    $picker = Wait-For 'the export file picker' { Find-Window $Process $exportPicker }
    $native::ClickNativeDialogButton($Process.Id, $picker.Current.NativeWindowHandle, 1)
    Wait-For 'the export file picker to close' { $null -eq (Find-Window $Process $exportPicker) } | Out-Null
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-fs-browser-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'freestanding project'
$source = Join-Path $project 'src'
$state = Join-Path $scratch 'state'
$legacy = Join-Path $project 'system.img'
$checked = Join-Path $project 'checked version.img'
$damaged = Join-Path $project 'bad checksum.img'
$exported = Join-Path $project 'notes.txt'
$process = $null
$passed = $false

try {
    foreach ($directory in @($source, $state)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"target":"freestanding","storage":"system.img","dependencies":{}}', $utf8)
    [IO.File]::WriteAllText((Join-Path $source 'main.arcticc'), 'print("ARCTICFS_BROWSER_SMOKE");', $utf8)
    $fixture = [ArcticCIdeSmokeSupport.ArcticFsFixture]
    [byte[]] $original = $fixture::NewImage(1)
    [byte[]] $text = $utf8.GetBytes(('Pozdravljen, ' + [char]0x017E + "ivjo!`r`nIzvirne vrstice.`n"))
    $fixture::WriteRecord($original, 1, 2, '/docs/notes.txt', $text)
    $fixture::WriteRecord($original, 2, 1, '/docs', [byte[]]@())
    $fixture::WriteRecord($original, 3, 2, '/system.img', [byte[]]@(1, 2, 3))
    [IO.File]::WriteAllBytes($legacy, $original)
    [byte[]] $modern = $fixture::NewImage(2)
    $fixture::WriteRecord($modern, 1, 3, '/shortcut', $utf8.GetBytes('/detached target.txt'))
    $fixture::WriteRecord($modern, 2, 2, '/separate.txt', $utf8.GetBytes('new snapshot'))
    [IO.File]::WriteAllBytes($checked, $modern)
    $modern[512 + 17] = $modern[512 + 17] -bxor 1
    [IO.File]::WriteAllBytes($damaged, $modern)
    $expectedHashes = @{}
    foreach ($image in @($legacy, $checked, $damaged)) {
        $expectedHashes[$image] = (Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash
    }

    $process = Start-Editor $exe $project $state ''
    $window = Wait-For 'the freestanding project editor' { Find-EditorWindow $process 'main.arcticc' }
    Invoke-Button $process $window $browserName
    $dialog = Wait-For 'the ArcticFS browser' { Find-Window $process $browserName }
    Wait-ForBrowserText $process $dialog $imageField @($legacy, 'ArcticFS v1', $expectedHashes[$legacy])
    $catalog = Wait-For 'the ArcticFS catalog tree' { Find-Control $dialog 'Katalog ArcticFS' ($controlType::Tree) }
    $folder = Find-CatalogItem $catalog 'docs'
    Select-CatalogItem $folder
    Wait-ForBrowserText $process $dialog $recordField @('/docs', 'Mapa')
    Wait-ForButtonState $dialog 'Izvozi datoteko' $false
    $folder.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $note = Find-CatalogItem $catalog 'notes.txt'
    $noteParent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($note)
    if ($noteParent.Current.Name -cne 'docs') { throw 'The note is not listed inside its directory.' }
    Select-CatalogItem $note
    Wait-ForBrowserText $process $dialog $recordField @('/docs/notes.txt', 'Besedilna datoteka', "$($text.Length) B")
    Save-WithDefaultName $process $dialog
    Wait-For 'the exported text file' { Test-Path -LiteralPath $exported -PathType Leaf } | Out-Null
    if ([BitConverter]::ToString([IO.File]::ReadAllBytes($exported)) -cne [BitConverter]::ToString($text)) {
        throw 'The exported note did not match the stored bytes.'
    }
    Write-Output 'PASS The configured ArcticFS v1 image opened automatically, displayed its catalog hierarchy and SHA-256, and exported UTF-8 bytes exactly.'

    [IO.File]::WriteAllBytes($exported, [byte[]]@(77))
    Save-WithDefaultName $process $dialog
    Wait-ForBrowserText $process $dialog $exportField @('Izvoz ni uspel') ($controlType::StatusBar)
    if ([BitConverter]::ToString([IO.File]::ReadAllBytes($exported)) -cne '4D') { throw 'Export replaced an existing file.' }
    Select-CatalogItem (Find-CatalogItem $catalog 'system.img')
    Wait-ForBrowserText $process $dialog $recordField @('/system.img', '3 B')
    Save-WithDefaultName $process $dialog
    Wait-ForBrowserText $process $dialog $exportField @('Izvoz ni uspel', $legacy) ($controlType::StatusBar)
    Write-Output 'PASS Export left both a pre-existing destination and the selected source image unchanged.'

    $writer = [IO.File]::Open($checked, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::Read)
    try {
        Open-ArcticFsImage $process $dialog $checked
        Wait-ForBrowserText $process $dialog $imageField @('Slike ArcticFS ni bilo', 'in use')
        Wait-ForButtonState $dialog 'Izvozi datoteko' $false
    } finally { $writer.Dispose() }
    Open-ArcticFsImage $process $dialog $checked
    Wait-ForBrowserText $process $dialog $imageField @($checked, 'ArcticFS v2', $expectedHashes[$checked])
    Select-CatalogItem (Find-CatalogItem $catalog 'shortcut')
    Wait-ForBrowserText $process $dialog $recordField @('/shortcut', 'Simbolna povezava', '/detached target.txt')
    Wait-ForButtonState $dialog 'Izvozi datoteko' $false
    Write-Output 'PASS A volume with an open writer was refused. The detached v2 image opened and its symbolic link remained metadata.'

    Open-ArcticFsImage $process $dialog $damaged
    Wait-ForBrowserText $process $dialog $imageField @($damaged, 'Katalog ArcticFS ni veljaven', 'checksum mismatch')
    Wait-ForButtonState $dialog 'Izvozi datoteko' $false
    if ($null -ne (Find-Control $catalog 'shortcut' ($controlType::TreeItem))) { throw 'The invalid image left the previous catalog visible.' }
    foreach ($image in $expectedHashes.Keys) {
        if ((Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash -cne $expectedHashes[$image]) {
            throw "The browser modified '$image'."
        }
    }
    Write-Output 'PASS A corrupted v2 catalog cleared stale entries and disabled export. All input hashes remained unchanged.'

    $native::Close($process.Id, $dialog.Current.NativeWindowHandle)
    Wait-For 'the browser dialog to close' { $null -eq (Find-Window $process $browserName) } | Out-Null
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
