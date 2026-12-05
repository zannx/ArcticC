#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [switch] $Desktop,
    [string] $NativeToolchainDirectory,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)

function Invoke-BoundedSmokeProcess(
    [string] $Executable,
    [string[]] $Arguments,
    [string] $Directory,
    [int] $LimitSeconds,
    [string] $InputText = '',
    [switch] $StopProcessTree
) {
    $startInfo = [Diagnostics.ProcessStartInfo]::new($Executable)
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.WorkingDirectory = $Directory
    # Windows PowerShell predates ProcessStartInfo.ArgumentList. These arguments are fixed switches or Windows paths.
    $startInfo.Arguments = ($Arguments | ForEach-Object { '"' + ($_ -replace '(\\+)$', '$1$1') + '"' }) -join ' '
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8
    $startInfo.StandardErrorEncoding = $utf8
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $limit = $LimitSeconds * 1000
    $process = [Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) { throw "Could not start '$Executable'." }
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $inputStream = $process.StandardInput.BaseStream
        if ($InputText.Length -gt 0) {
            # Write UTF-8 bytes directly so Windows PowerShell's console encoding cannot alter the stdin frame.
            $bytes = $utf8.GetBytes($InputText)
            $write = $inputStream.WriteAsync($bytes, 0, $bytes.Length)
            if (!$write.Wait([int][Math]::Max(0, $limit - $timer.ElapsedMilliseconds))) {
                throw "Timed out sending the smoke input to '$($Arguments[0])'."
            }
        }
        $inputStream.Close()

        if (!$process.WaitForExit([int][Math]::Max(0, $limit - $timer.ElapsedMilliseconds))) {
            throw "Smoke process '$($Arguments[0])' exceeded its ${LimitSeconds}s limit."
        }
        $read = [Threading.Tasks.Task]::WhenAll([Threading.Tasks.Task[]]@($stdout, $stderr))
        if (!$read.Wait([int][Math]::Max(0, $limit - $timer.ElapsedMilliseconds))) {
            throw "Timed out reading the smoke result from '$($Arguments[0])'."
        }
        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            Output = $stdout.GetAwaiter().GetResult()
            Errors = $stderr.GetAwaiter().GetResult()
        }
    } finally {
        try {
            if (!$process.HasExited -and $StopProcessTree) {
                if ($PSVersionTable.PSEdition -eq 'Core') {
                    $process.Kill($true)
                } else {
                    $taskKill = Join-Path $env:SystemRoot 'System32\taskkill.exe'
                    & $taskKill /PID $process.Id /T /F 2>$null | Out-Null
                }
            }
        } finally {
            if (!$process.HasExited) {
                $process.Kill()
                if (!$process.WaitForExit(5000)) { throw "Could not stop smoke process '$($Arguments[0])'." }
            }
            $process.Dispose()
        }
    }
}

function Assert-CleanWorkerResult($Result, [string] $Worker) {
    if ($Result.ExitCode -ne 0 -or $Result.Errors.Length -gt 0) {
        throw "$Worker exited with code $($Result.ExitCode). $($Result.Errors) $($Result.Output)"
    }
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-workflow-' + [Guid]::NewGuid().ToString('N'))
$tests = Join-Path $scratch 'test cases'
$entry = Join-Path $scratch 'editor buffer.arcticc'
$passing = Join-Path $tests 'pass.test.arcticc'
$failing = Join-Path $tests 'fail.test.arcticc'
$module = Join-Path $tests 'failure source.arcticc'

try {
    [IO.Directory]::CreateDirectory($tests) | Out-Null
    [IO.File]::WriteAllText($entry, 'print("DISK_FILE_MUST_NOT_RUN");', $utf8)
    [IO.File]::WriteAllText($passing, 'print("IDE_TEST_PASS"); assert(2 + 2 == 4); assert(readLine() == null);', $utf8)
    [IO.File]::WriteAllText($failing, 'import "./failure source.arcticc" as witness; print("IDE_TEST_FAIL"); witness.Trigger();', $utf8)
    [IO.File]::WriteAllText($module, "func Trigger() {`n    assert(false);`n}", $utf8)

    Write-Output '=== Interpreter worker ==='
    $sourceMarker = 'IDE_EDITOR_' + [char]::ConvertFromUtf32(0x1F680) + ':'
    $runtimeInput = 'INPUT_' + [char]0x010D
    $source = 'print("' + $sourceMarker + '"); print(readLine());'
    $length = $source.Length.ToString([Globalization.CultureInfo]::InvariantCulture)
    $editorArgs = @('--editor-worker', $entry)
    $editor = Invoke-BoundedSmokeProcess $exe $editorArgs $scratch $TimeoutSeconds "$length`n$source$runtimeInput`n"
    Assert-CleanWorkerResult $editor 'The interpreter worker'
    if ($editor.Output -cne ($sourceMarker + $runtimeInput)) {
        throw "The worker did not run the UTF-16-length editor buffer and read its following UTF-8 input line. Received '$($editor.Output)'."
    }
    $incompleteLength = ($source.Length + 1).ToString([Globalization.CultureInfo]::InvariantCulture)
    $incomplete = Invoke-BoundedSmokeProcess $exe $editorArgs $scratch $TimeoutSeconds "$incompleteLength`n$source"
    if ($incomplete.ExitCode -ne 1 -or $incomplete.Output.Length -ne 0 -or
        !$incomplete.Errors.Contains('The editor did not send the complete source.')) {
        throw "The interpreter worker accepted a truncated source frame. $($incomplete.Errors) $($incomplete.Output)"
    }
    Write-Output 'PASS The interpreter executes the editor buffer, reads the next input line, and rejects a truncated UTF-16 frame.'

    Write-Output '=== Test worker ==='
    $passWorker = Invoke-BoundedSmokeProcess $exe @('--test-worker', $passing) $scratch $TimeoutSeconds
    $failWorker = Invoke-BoundedSmokeProcess $exe @('--test-worker', $failing) $scratch $TimeoutSeconds
    Assert-CleanWorkerResult $passWorker 'The passing test worker'
    Assert-CleanWorkerResult $failWorker 'The failing test worker'
    $passResult = $passWorker.Output | ConvertFrom-Json
    $failResult = $failWorker.Output | ConvertFrom-Json
    if ($passResult.Passed -ne $true -or $passResult.Output -cne 'IDE_TEST_PASS' -or
        $null -ne $passResult.FailureSpan -or $null -ne $passResult.FailureMessage) {
        throw "The passing case did not return the expected structured test result. $($passWorker.Output)"
    }
    if ($failResult.Passed -ne $false -or $failResult.Output -cne 'IDE_TEST_FAIL' -or
        $failResult.FailureMessage -cne 'Assertion failed.' -or $null -eq $failResult.FailureSpan -or
        $failResult.FailureSpan.FilePath -ine $module -or $failResult.FailureSpan.Line -ne 2 -or
        $failResult.FailureSpan.Column -ne 5) {
        throw "The failing case did not return its assertion and imported source location. $($failWorker.Output)"
    }
    Write-Output 'PASS The test worker returns structured PASS and FAIL results with output and the exact imported assertion location.'
} finally {
    if ([IO.Directory]::Exists($scratch)) {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).ProviderPath
        if ($resolvedScratch -ine $scratch -or [IO.Path]::GetDirectoryName($resolvedScratch) -ine [IO.Path]::GetDirectoryName($scratch) -or
            ([IO.File]::GetAttributes($resolvedScratch) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The worker fixture resolved outside its original temporary path.'
        }
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    }
}

if ($Desktop) {
    $toolchain = if ($NativeToolchainDirectory) { (Resolve-Path -LiteralPath $NativeToolchainDirectory).ProviderPath }
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $suites = @(
        @{ Script = 'Test-IdeRecovery.ps1'; Options = @() },
        @{ Script = 'Test-IdeProjectRun.ps1'; Options = if ($toolchain) { @('-NativeToolchainDirectory', $toolchain) } else { @() } },
        @{ Script = 'Test-IdeNavigation.ps1'; Options = @() },
        @{ Script = 'Test-IdeActivity.ps1'; Options = @('-VerifyCancellation') },
        @{ Script = 'Test-IdeDesignerPreview.ps1'; Options = @('-VerifyOccupiedPort') },
        @{ Script = 'Test-IdeBootImageInspector.ps1'; Options = @() },
        @{ Script = 'Test-IdeArcticFsBrowser.ps1'; Options = @() }
    )
    foreach ($suite in $suites) {
        $script = Join-Path $PSScriptRoot $suite.Script
        Write-Output "=== $($suite.Script) ==="
        $desktopArgs = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-STA', '-File', $script,
            '-IdePath', $exe, '-TimeoutSeconds', "$TimeoutSeconds") + @($suite.Options | Where-Object { $_ })
        $result = Invoke-BoundedSmokeProcess $windowsPowerShell $desktopArgs $PSScriptRoot ($TimeoutSeconds * 20) -StopProcessTree
        Write-Output $result.Output.TrimEnd()
        if ($result.ExitCode -ne 0) { throw "$($suite.Script) failed with exit code $($result.ExitCode). $($result.Errors)" }
        if ($result.Errors.Length -gt 0) { Write-Warning $result.Errors.TrimEnd() }
    }
}
