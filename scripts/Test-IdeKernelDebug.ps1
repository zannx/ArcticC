#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [Parameter(Mandatory = $true)]
    [string] $QemuPath,
    [string] $ToolchainDirectory = 'C:\msys64\ucrt64\bin',
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 40
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    & $windowsPowerShell -NoProfile -ExecutionPolicy Bypass -STA -File $PSCommandPath `
        -IdePath (Resolve-Path -LiteralPath $IdePath).ProviderPath `
        -QemuPath (Resolve-Path -LiteralPath $QemuPath).ProviderPath `
        -ToolchainDirectory (Resolve-Path -LiteralPath $ToolchainDirectory).ProviderPath -TimeoutSeconds $TimeoutSeconds
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticCIdeSmokeSupport
{
    public static class KernelDebugArguments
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

$profilesTitle = 'Profili zagona'
$profileQueryName = 'Poi' + [char]0x0161 + [char]0x010D + 'i profil ali ukaz'
$profileTargetName = 'Na' + [char]0x010D + 'in zagona profila'
$kernelTarget = 'Jedro x86 ' + [char]0x00B7 + ' GDB'
$debugViewName = 'Prikaz razhro' + [char]0x0161 + [char]0x010D + 'evanja'
$debugStatusName = 'Stanje razhro' + [char]0x0161 + [char]0x010D + 'evanja'
$memoryAddressName = [string]([char]0x0160) + 'estnajsti' + [char]0x0161 + 'ki naslov'
$runProject = 'Za' + [char]0x017E + 'eni projekt'

function Select-SmokeComboOption($Process, $Window, [string] $Caption, [string] $Value) {
    $selector = Wait-For "the enabled '$Caption' selector" {
        $candidate = Find-Control $Window $Caption ($controlType::ComboBox)
        if ($null -ne $candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    $expand = $selector.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    try {
        $item = Wait-For "the '$Value' option in '$Caption'" {
            $candidate = Find-Control $selector $Value ($controlType::ListItem)
            if ($null -ne $candidate) { return $candidate }

            # A native WinForms dropdown can expose the popup as a separate desktop child.
            $owner = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
            foreach ($ownedWindow in $root.FindAll($scope::Children, $owner)) {
                $candidate = Find-Control $ownedWindow $Value ($controlType::ListItem)
                if ($null -ne $candidate) { return $candidate }
            }
        }
        $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $selection.Select()
    } finally {
        if ($expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) { $expand.Collapse() }
    }
    Wait-For "the selected '$Value' option" {
        $native::Read($Process.Id, $selector.Current.NativeWindowHandle) -ceq $Value
    } | Out-Null
}

function New-KernelDebugProfile($Process, $Window) {
    Invoke-Button $Process $Window $profilesTitle
    $picker = Wait-For 'the run-profile picker' { Find-Window $Process $profilesTitle }
    $query = Wait-For 'the run-profile search field' { Find-Control $picker $profileQueryName ($controlType::Edit) }
    $native::SetEdit($Process.Id, $query.Current.NativeWindowHandle, 'Nov profil zagona')
    $native::PressKey($Process.Id, $query.Current.NativeWindowHandle, 0x0D, 0x1C) # VK_RETURN
    $dialog = Wait-For 'the new run profile dialog' { Find-Window $Process 'Nov profil zagona' }
    Select-SmokeComboOption $Process $dialog $profileTargetName $kernelTarget
    $field = Wait-For 'the profile name field' { Find-Control $dialog 'Ime profila' ($controlType::Edit) }
    $native::SetEdit($Process.Id, $field.Current.NativeWindowHandle, 'Kernel debug smoke')
    Invoke-Button $Process $dialog 'Shrani profil'
    Wait-For 'saving and selecting the kernel-debug profile' {
        $selected = 'Profil zagona ' + [char]0x00B7 + ' Kernel debug smoke'
        Find-Control $Window $selected ($controlType::Text)
    } | Out-Null
}

function Read-KernelDebugStatus($Process, $Window) {
    $named = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $debugStatusName)
    foreach ($candidate in $Window.FindAll($scope::Descendants, $named)) {
        $handle = $candidate.Current.NativeWindowHandle
        if ($handle -ne 0 -and !$candidate.Current.IsOffscreen) { return $native::Read($Process.Id, $handle) }
    }
    return ''
}

function Wait-ForKernelStop($Process, $Window, [int] $Line) {
    $expected = 'Ustavljeno ' + [char]0x00B7 + " main.arcticc:${Line}"
    Wait-For "the debugger to stop at main.arcticc:${Line}" {
        $actual = Read-KernelDebugStatus $Process $Window
        if ($actual -match 'ni uspelo') { throw "Kernel debugging failed: $actual" }
        $actual -ceq $expected
    } | Out-Null
}

function Get-QemuProcesses {
    Get-CimInstance Win32_Process -Filter "Name LIKE 'qemu-system-%' OR Name LIKE 'qemu-kvm%'"
}

function Get-ProcessArgument([string[]] $Arguments, [string] $Option) {
    $index = [Array]::IndexOf($Arguments, $Option)
    if ($index -ge 0 -and $index + 1 -lt $Arguments.Length) { return $Arguments[$index + 1] }
}

function Test-WorkspaceKernelPath([string] $Path) {
    return $Path -and [IO.Path]::IsPathRooted($Path) -and
        [IO.Path]::GetFullPath($Path).StartsWith($work + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetExtension($Path) -ceq '.bin'
}

function Test-OwnedQemu($Guest, $Editor) {
    if ($Guest.ParentProcessId -ne $Editor.Id -or $Guest.ExecutablePath -ine $qemu -or !$Guest.CommandLine) { return $false }
    $arguments = [ArcticCIdeSmokeSupport.KernelDebugArguments]::Split($Guest.CommandLine)
    $kernel = Get-ProcessArgument $arguments '-kernel'
    return Test-WorkspaceKernelPath $kernel
}

function Assert-QemuConfiguration($Guest) {
    $arguments = [ArcticCIdeSmokeSupport.KernelDebugArguments]::Split($Guest.CommandLine)
    foreach ($option in @(@('-machine', 'pc,accel=tcg'), @('-m', '32M'), @('-smp', '1'), @('-nic', 'none'),
            @('-monitor', 'none'), @('-qmp', 'stdio'), @('-display', 'none'), @('-gdb', 'chardev:arcticc-kernel-debug'))) {
        if (@($arguments | Where-Object { $_ -ceq $option[0] }).Count -ne 1 -or
            (Get-ProcessArgument $arguments $option[0]) -cne $option[1]) {
            throw "Unexpected QEMU option: '$($option -join ' ')'."
        }
    }
    if ('-S' -cnotin $arguments -or '-nodefaults' -cnotin $arguments -or '-no-user-config' -cnotin $arguments -or
        @($arguments | Where-Object { $_ -cmatch '^-(accel|drive|blockdev|hd[a-d]|fd[a-b]|cdrom|net|netdev|enable-kvm|s|virtfs|fsdev|readconfig)$' }).Count -ne 0) {
        throw 'QEMU did not use the isolated diskless debugger configuration.'
    }
    if (@($arguments | Where-Object { $_ -cmatch '^pipe,id=arcticc-kernel-debug,path=arcticc-kernel-[A-F0-9]{32}$' }).Count -ne 1) {
        throw 'QEMU did not use a private, per-session debugger pipe.'
    }
    for ($i = 1; $i -lt $arguments.Length - 1; $i++) {
        if ($arguments[$i] -ceq '-device' -and $arguments[$i + 1] -cnotmatch '^VGA(?:,|$)') {
            throw 'The diskless test guest must use only the explicit VGA device.'
        }
        if ($arguments[$i] -ceq '-chardev' -and $arguments[$i + 1] -cmatch '^socket,') {
            throw 'The debugger must use local pipes instead of QEMU socket chardevs.'
        }
    }
}

function Test-OwnedGdb($Candidate, $Editor) {
    return $Candidate.ParentProcessId -eq $Editor.Id -and $Candidate.ExecutablePath -ieq $gdb -and
        $Candidate.CommandLine -and $Candidate.CommandLine.Contains('--interpreter=mi2')
}

function Find-OwnedGdb($Editor) {
    Get-CimInstance Win32_Process -Filter "Name = 'gdb.exe' AND ParentProcessId = $($Editor.Id)" |
        Where-Object { Test-OwnedGdb $_ $Editor } | Select-Object -First 1
}

function Find-OwnedBridge($Debugger) {
    $all = @(Get-CimInstance Win32_Process -Filter "Name = 'ArcticC.Ide.exe' OR Name = 'cmd.exe' OR Name = 'sh.exe'")
    foreach ($candidate in $all) {
        if ($candidate.ExecutablePath -ine $exe -or !$candidate.CommandLine) { continue }
        $arguments = [ArcticCIdeSmokeSupport.KernelDebugArguments]::Split($candidate.CommandLine)
        if ($arguments.Length -ne 4 -or $arguments[1] -cne '--kernel-gdb-bridge' -or
            $arguments[2] -cnotmatch '^ArcticC\.KernelGdb\.[A-F0-9]{32}$' -or
            $arguments[3] -cne [string]$Debugger.ParentProcessId) { continue }

        $parentId = $candidate.ParentProcessId
        for ($depth = 0; $depth -lt 3; $depth++) {
            if ($parentId -eq $Debugger.ProcessId) { return $candidate }
            $parent = $all | Where-Object ProcessId -eq $parentId | Select-Object -First 1
            if ($null -eq $parent) { break }
            $parentId = $parent.ParentProcessId
        }
    }
}

function Assert-NoDebuggerListener([uint32[]] $ProcessIds) {
    $listeners = @(Get-NetTCPConnection -State Listen | Where-Object { $_.OwningProcess -in $ProcessIds })
    if ($listeners.Count) { throw 'The QEMU kernel debugger exposed a TCP listener.' }
}

function Get-CpuRegister([string] $Registers, [string] $RegisterName) {
    if ($Registers -notmatch "(?im)^\s*${RegisterName}\s+0x([0-9a-f]{1,8})\s*$") {
        throw "The debugger did not report a 32-bit '$RegisterName' register."
    }
    return [Convert]::ToUInt32($Matches[1], 16)
}

function Assert-GuestBootBytes([string] $MemoryDump, [string] $Kernel) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Kernel))
    try { $expected = $reader.ReadBytes(64) } finally { $reader.Dispose() }
    if ($expected.Length -ne 64 -or [BitConverter]::ToUInt32($expected, 0) -ne 0x1BADB002) {
        throw 'The fixture is missing the Multiboot v1 header at its declared load address.'
    }
    $actual = [Collections.Generic.List[byte]]::new()
    $rows = [Regex]::Matches($MemoryDump, '(?im)^[ \t]*([0-9a-f]{1,16})[ \t]+([0-9a-f]{2})[ \t]+([0-9a-f]{2})[ \t]+([0-9a-f]{2})[ \t]+([0-9a-f]{2})(?=[ \t]|$)')
    foreach ($row in $rows) {
        $address = [Convert]::ToUInt64($row.Groups[1].Value, 16)
        if ($address -ne (0x100000 + $actual.Count)) { throw 'The guest memory dump contained a gap.' }
        for ($column = 2; $column -le 5; $column++) { $actual.Add([Convert]::ToByte($row.Groups[$column].Value, 16)) }
    }
    if ([BitConverter]::ToString($actual.ToArray()) -cne [BitConverter]::ToString($expected)) {
        throw 'The guest memory dump did not match the first 64 bytes of the exact boot image.'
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
$toolchain = (Resolve-Path -LiteralPath $ToolchainDirectory).ProviderPath
$gcc = (Resolve-Path -LiteralPath (Join-Path $toolchain 'gcc.exe')).ProviderPath
$gdb = (Resolve-Path -LiteralPath (Join-Path $toolchain 'gdb.exe')).ProviderPath
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-kernel-debug-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'project with spaces'
$work = Join-Path $scratch 'vm work'
$stateRoot = Join-Path $scratch 'state'
$source = Join-Path $project 'main.arcticc'
$layoutFixture = Join-Path $PSScriptRoot '..\Examples\freestanding-visual-constraints\layout.arcticui'
$sourceText = @'
func DebugCheck() {
    first = 2;
    second = first + 3;
    return second;
}

func Povecaj(vrednost) {
    return vrednost + 1;
}

answer = DebugCheck();
print("ARCTICC_KERNEL_DEBUG:");
print(answer);
print("\n");
'@
$process = $null
$debugger = $null
$bridge = $null
$passed = $false

try {
    foreach ($directory in @($project, $work, $stateRoot)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    [IO.File]::Copy($layoutFixture, (Join-Path $project 'layout.arcticui'))
    [IO.File]::WriteAllText($source, $sourceText, $utf8)
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"target":"freestanding","dependencies":{}}', $utf8)

    $info = [Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $project
    $info.Arguments = '"' + $project + '"'
    $info.EnvironmentVariables['LOCALAPPDATA'] = $stateRoot
    $info.EnvironmentVariables['TMP'] = $work
    $info.EnvironmentVariables['TEMP'] = $work
    $info.EnvironmentVariables['ARCTICC_GCC'] = $gcc
    $info.EnvironmentVariables['ARCTICC_GDB'] = $gdb
    $info.EnvironmentVariables['ARCTICC_QEMU'] = $qemu
    $info.EnvironmentVariables['PATH'] = $toolchain + ';' + $info.EnvironmentVariables['PATH']
    if (@(Get-QemuProcesses).Count) { throw 'Close existing QEMU instances before running this smoke test.' }

    $process = [Diagnostics.Process]::Start($info)
    $window = Wait-For 'the temporary project startup editor' { Find-EditorWindow $process 'layout.arcticui' }
    Open-File $process $window $source
    $window = Wait-For 'the main.arcticc source tab' { Find-EditorWindow $process 'main.arcticc' }
    $sourceField = Wait-For 'DebugCheck in the source editor' { Find-TextControl $process $window 'func DebugCheck()' }
    $sourceHandle = $sourceField.Current.NativeWindowHandle
    $position = $native::Read($process.Id, $sourceHandle).IndexOf('first = 2;', [StringComparison]::Ordinal)
    if ($position -lt 0) { throw 'The fixture breakpoint line was not found.' }
    $native::Select($process.Id, $sourceHandle, $position, $position)
    $native::PressKey($process.Id, $sourceHandle, 0x78, 0x43) # VK_F9
    New-KernelDebugProfile $process $window
    Wait-ForButtonState $window $runProject $true
    $native::PressKey($process.Id, $sourceHandle, 0x74, 0x3F) # VK_F5
    $guest = Wait-For 'the sole QEMU process owned by the smoke IDE' {
        $guests = @(Get-QemuProcesses)
        if ($guests.Count -gt 1) { throw 'Expected no more than one QEMU process.' }
        if ($guests.Count -eq 1 -and (Test-OwnedQemu $guests[0] $process)) { $guests[0] }
    }
    Assert-QemuConfiguration $guest
    $kernel = Get-ProcessArgument ([ArcticCIdeSmokeSupport.KernelDebugArguments]::Split($guest.CommandLine)) '-kernel'
    if (!(Test-WorkspaceKernelPath $kernel)) { throw 'QEMU did not boot a build from this temporary fixture.' }
    $debugger = Wait-For 'the dedicated GDB process' { Find-OwnedGdb $process }
    $bridge = Wait-For 'the private GDB bridge' { Find-OwnedBridge $debugger }
    Assert-NoDebuggerListener @($guest.ProcessId, $debugger.ProcessId, $bridge.ProcessId)
    Write-Output 'PASS The explicit kernel debug profile ran one diskless 32 MB QEMU with one TCG vCPU and a private GDB channel.'

    Wait-ForKernelStop $process $window 2
    Wait-ForButtonState $window 'Naslednji stavek' $true
    $symbols = Join-Path ([IO.Path]::GetDirectoryName($kernel)) 'preview.symbols.elf'
    $imageHash = (Get-FileHash -LiteralPath $kernel -Algorithm SHA256).Hash
    $symbolHash = (Get-FileHash -LiteralPath $symbols -Algorithm SHA256).Hash
    Wait-For 'proof of the matching image, symbol file and DebugCheck function' {
        $log = Find-TextControl $process $window "Slika jedra SHA-256 $imageHash"
        if ($null -ne $log) {
            $trace = $native::Read($process.Id, $log.Current.NativeWindowHandle)
            $trace.Contains("Simboli jedra SHA-256 $symbolHash") -and
                $trace -match '(?m)^GDB[^\r\n]*DebugCheck[^\r\n]*main\.arcticc:2\b'
        }
    } | Out-Null
    Write-Output 'PASS The debugger reported the hashes of the exact boot image and its matching ELF symbols.'
    Write-Output 'PASS GDB hit the DebugCheck breakpoint on main.arcticc:2.'

    $native::PressKey($process.Id, $sourceHandle, 0x79, 0x44) # VK_F10
    Wait-ForKernelStop $process $window 3
    Wait-ForButtonState $window 'Naslednji stavek' $true
    Write-Output 'PASS F10 stopped at the next ArcticC source statement on main.arcticc:3.'

    Select-SmokeComboOption $process $window $debugViewName 'Registri'
    $registers = Wait-For 'EIP and ESP in the register view' {
        $field = Find-Control $window 'Podrobnosti izvajanja' ($controlType::Edit)
        if ($null -ne $field -and !$field.Current.IsOffscreen) {
            $registerText = $native::Read($process.Id, $field.Current.NativeWindowHandle)
            if ($registerText -match '(?im)^\s*eip\s+0x' -and $registerText -match '(?im)^\s*esp\s+0x') { $registerText }
        }
    }
    $programCounter = Get-CpuRegister $registers 'eip'
    $stackPointer = Get-CpuRegister $registers 'esp'
    $imageLength = (Get-Item -LiteralPath $kernel).Length
    if ($programCounter -lt 0x100000 -or $programCounter -ge (0x100000 + $imageLength) -or
        $stackPointer -lt 0x100000 -or $stackPointer -ge 32MB) {
        throw 'The debugger register snapshot did not point into the loaded kernel and guest RAM.'
    }
    Write-Output ('PASS The IDE read 32-bit guest registers EIP=0x{0:X8} and ESP=0x{1:X8}.' -f $programCounter, $stackPointer)

    Select-SmokeComboOption $process $window $debugViewName 'Pomnilnik'
    $address = Wait-For 'the guest memory address field' { Find-Control $window $memoryAddressName ($controlType::Edit) }
    $native::SetEdit($process.Id, $address.Current.NativeWindowHandle, '0x100000')
    Invoke-Button $process $window 'Preberi pomnilnik'
    $memoryDump = Wait-For 'Multiboot header bytes in guest memory' {
        $field = Find-Control $window 'Bajti pomnilnika' ($controlType::Edit)
        if ($null -ne $field -and !$field.Current.IsOffscreen) {
            $memoryText = $native::Read($process.Id, $field.Current.NativeWindowHandle)
            if ($memoryText -match '(?im)^0*100000\s+02\s+B0\s+AD\s+1B') { $memoryText }
        }
    }
    Assert-GuestBootBytes $memoryDump $kernel
    Write-Output 'PASS The IDE read 64 guest bytes at 0x100000 that match the boot image byte for byte.'

    Invoke-Button $process $window 'Ustavi program'
    Wait-For 'QEMU, GDB and its bridge to exit' {
        @(Get-QemuProcesses).Count -eq 0 -and
        !(Get-CimInstance Win32_Process -Filter "ProcessId = $($debugger.ProcessId)" | Where-Object CreationDate -eq $debugger.CreationDate) -and
        !(Get-CimInstance Win32_Process -Filter "ProcessId = $($bridge.ProcessId)" | Where-Object CreationDate -eq $bridge.CreationDate)
    } | Out-Null
    Wait-ForButtonState $window 'Naslednji stavek' $false
    Write-Output 'PASS Stop closed the owned QEMU, GDB and private bridge processes.'
    $native::Close($process.Id, $window.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
        if ($null -eq $debugger) { $debugger = Find-OwnedGdb $process }
        if ($null -eq $bridge -and $null -ne $debugger) { $bridge = Find-OwnedBridge $debugger }
        if (!$process.HasExited) { $null = $process.CloseMainWindow(); $null = $process.WaitForExit(5000) }
        foreach ($candidate in @(Get-QemuProcesses)) {
            if (Test-OwnedQemu $candidate $process) { Stop-Process -Id $candidate.ProcessId -Force -ErrorAction SilentlyContinue }
        }
        foreach ($owned in @($bridge, $debugger)) {
            if ($null -eq $owned) { continue }
            $match = Get-CimInstance Win32_Process -Filter "ProcessId = $($owned.ProcessId)" |
                Where-Object { $_.CreationDate -eq $owned.CreationDate -and $_.ExecutablePath -ieq $owned.ExecutablePath }
            if ($null -ne $match) { Stop-Process -Id $owned.ProcessId -Force -ErrorAction SilentlyContinue }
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
