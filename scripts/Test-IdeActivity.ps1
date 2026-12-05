#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [switch] $VerifyCancellation,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
    $forward = @('-IdePath', $exe, '-TimeoutSeconds', $TimeoutSeconds)
    if ($VerifyCancellation) { $forward += '-VerifyCancellation' }
    & $windowsPowerShell -NoProfile -STA -File $PSCommandPath @forward
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ArcticCIdeActivitySmoke
{
    public static class ListMouse
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        public static void Click(int processId, long handle, int x, int y)
        {
            var window = new IntPtr(handle);
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != processId)
                throw new InvalidOperationException("The list window does not belong to this smoke IDE process.");
            var point = (IntPtr)((y << 16) | x);
            if (!PostMessage(window, 0x0201, (IntPtr)1, point) || !PostMessage(window, 0x0202, IntPtr.Zero, point))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
'@

function Find-VisibleControl($Parent, [string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $Name)
    foreach ($candidate in $Parent.FindAll($scope::Descendants, $condition)) {
        if (!$candidate.Current.IsOffscreen) { return $candidate }
    }
    return $null
}

function Get-RowCellText($Row) {
    $cells = @($Row.Current.Name)
    foreach ($child in $Row.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        if ($child.Current.Name) { $cells += $child.Current.Name }
    }
    return ($cells -join ' | ')
}

function Find-ActivityRow($List, [string] $File, [string] $Category) {
    $listItem = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::ListItem)
    $dataItem = [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, $controlType::DataItem)
    $condition = [System.Windows.Automation.OrCondition]::new($listItem, $dataItem)
    foreach ($row in $List.FindAll($scope::Descendants, $condition)) {
        $text = Get-RowCellText $row
        if ($text.Contains($File) -and $text.Contains($Category)) { return $row }
    }
    return $null
}

function Select-ListItem($Item) {
    $selection = $Item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    Wait-For "the '$($Item.Current.Name)' selection" { $selection.Current.IsSelected } | Out-Null
}

function Select-ActivityRow($Process, $List, $Row, [string] $File, [string] $Category) {
    if ($row.Current.IsOffscreen) {
        $scroll = $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
        $scroll.ScrollIntoView()
    }
    $itemBounds = $row.Current.BoundingRectangle
    $listBounds = $list.Current.BoundingRectangle
    $x = [int]([Math]::Max($itemBounds.X, $listBounds.X) - $listBounds.X + 8)
    $y = [int]($itemBounds.Y - $listBounds.Y + $itemBounds.Height / 2)
    if ($x -lt 0 -or $x -ge $listBounds.Width -or $y -lt 0 -or $y -ge $listBounds.Height) {
        throw "The expected '$Category' row is outside the visible activity list."
    }
    # Native UIA Select can retain the previous WinForms ListView selection after rows are rebuilt.
    [ArcticCIdeActivitySmoke.ListMouse]::Click($Process.Id, $list.Current.NativeWindowHandle, $x, $y)
    $collectionSelection = $list.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
    Wait-For "the selected '$Category' row for $File" {
        $selected = @($collectionSelection.Current.GetSelection())
        $selected.Count -eq 1 -and (Get-RowCellText $selected[0]).Contains($File) -and
            (Get-RowCellText $selected[0]).Contains($Category)
    } | Out-Null
}

function Open-Problem($Process, $Window, [string] $File, [string] $Category) {
    Invoke-Button $Process $Window $problemsName
    $list = Wait-For 'the Problems list' { Find-VisibleControl $Window $problemsListName }
    $row = Wait-For "the '$Category' problem for $File" { Find-ActivityRow $list $File $Category }
    Select-ActivityRow $Process $list $row $File $Category
    Invoke-Button $Process $Window 'Odpri mesto'
}

function Wait-ForSourceLocation($Process, [string] $File, [string] $Source, [string] $Token) {
    $offset = $Source.IndexOf($Token, [StringComparison]::Ordinal)
    if ($offset -lt 0) { throw "The token '$Token' is absent from the source fixture." }
    $tab = Wait-For "the '$File' source tab" { Find-EditorWindow $Process $File }
    Wait-For "the caret at '$Token' in '$File'" {
        $editor = Find-TextControl $Process $tab $Source
        if ($null -ne $editor) {
            $range = $native::Selection($Process.Id, $editor.Current.NativeWindowHandle)
            $range[0] -eq $offset
        }
    } | Out-Null
    return $tab
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-activity-smoke-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $scratch 'activity project'
$tests = Join-Path $project 'tests'
$state = Join-Path $scratch 'state'
$mainPath = Join-Path $project 'main.arcticc'
$mainSource = 'import "./compile-input.arcticc"; print("ACTIVITY_PROGRAM_OUTPUT\n"); print("ACTIVITY_OUTPUT_DECOY\n");'
$compileInput = Join-Path $project 'compile-input.arcticc'
$witnessFile = 'test-witness.arcticc'
$witnessSource = "func Trigger() {`n    assert(false);`n}"
$syntaxFile = 'syntax-problem.arcticc'
$syntaxSource = 'print("ACTIVITY_WORKSPACE_SYNTAX");' + "`n    marker = @;"
$layoutWarningsFile = 'layout-warning.arcticui'
$layoutWarningsSource = '<Window><ConstraintLayout>' + "`n" + '    <Button Text="Preview" Width="Match" LeftTo="parent.Left" />' + "`n" + '</ConstraintLayout></Window>'
$negativeTest = '01-negative.test.arcticc'
$positiveTest = '02-positive.test.arcticc'
$negativePath = Join-Path $tests $negativeTest
$positivePath = Join-Path $tests $positiveTest
$negativeSource = 'import "./test-witness.arcticc" as witness; witness.Trigger();'
$positiveSource = 'assert(2 + 2 == 4);'
$runProject = 'Za' + [char]0x017E + 'eni projekt'
$runTests = 'Za' + [char]0x017E + 'eni teste'
$runSelectedTest = 'Za' + [char]0x017E + 'eni izbrani test'
$runFailedTests = 'Ponovi neuspele'
$problemsName = 'Te' + [char]0x017E + 'ave'
$problemsListName = 'Seznam te' + [char]0x017E + 'av'
$detailsName = 'Podrobnosti izbranega testa'
$stopStarted = Join-Path $project 'test-cancellation-witness.txt'
$slowTest = Join-Path $tests '03-infinite.test.arcticc'
$process = $null
$passed = $false

function Assert-TestDetails($Process, $Window, [string] $Marker) {
    Wait-For "test Details containing '$Marker'" {
        $details = Find-VisibleControl $Window $detailsName
        $null -ne $details -and $native::Read($Process.Id, $details.Current.NativeWindowHandle).Contains($Marker)
    } | Out-Null
}

function Test-SelectiveTestRuns($Process, $Window) {
    $results = Wait-For 'the Tests results list before reruns' { Find-VisibleControl $Window 'Rezultati testov' }
    $positive = Wait-For 'the passing row available for rerun' { Find-ActivityRow $results $positiveTest 'Uspel' }
    Select-ActivityRow $Process $results $positive $positiveTest 'Uspel'

    $failedMarker = Join-Path $project 'reran-failed-test.txt'
    $selectedMarker = Join-Path $project 'reran-selected-test.txt'
    $unexpectedMarker = Join-Path $project 'reran-already-passing.txt'
    [IO.File]::WriteAllText($negativePath,
        'import "std:fs" as fs; result = fs.writeText("reran-failed-test.txt", "failed"); assert(result.ok);', $utf8)
    [IO.File]::WriteAllText($positivePath,
        'import "std:fs" as fs; result = fs.writeText("reran-selected-test.txt", "selected"); assert(result.ok); print("SELECTED_TEST_RESULT\n");', $utf8)
    Invoke-Button $Process $Window $runSelectedTest
    Wait-For 'the selected test worker to run from the project root' { Test-Path -LiteralPath $selectedMarker -PathType Leaf } | Out-Null
    Wait-ForButtonState $Window 'Projekt' $true
    Assert-TestDetails $Process $Window 'SELECTED_TEST_RESULT'
    if ((Test-Path -LiteralPath $failedMarker) -or $null -eq (Find-ActivityRow $results $negativeTest 'Neuspel')) {
        throw 'Run Selected reran the other test or discarded its prior failure.'
    }
    Write-Output 'PASS Run Selected ran exactly the chosen test from the project root and preserved the other failed result.'

    [IO.File]::WriteAllText($positivePath,
        'import "std:fs" as fs; fs.writeText("reran-already-passing.txt", "unexpected"); assert(false);', $utf8)
    Invoke-Button $Process $Window $runFailedTests
    Wait-For 'the failed test worker to run from the project root' { Test-Path -LiteralPath $failedMarker -PathType Leaf } | Out-Null
    Wait-For 'the repaired failed row to pass' { Find-ActivityRow $results $negativeTest 'Uspel' } | Out-Null
    Wait-ForButtonState $Window 'Projekt' $true
    Wait-ForButtonState $Window $runFailedTests $false
    Assert-TestDetails $Process $Window 'SELECTED_TEST_RESULT'
    if ((Test-Path -LiteralPath $unexpectedMarker) -or $null -eq (Find-ActivityRow $results $positiveTest 'Uspel')) {
        throw 'Rerun Failed also executed an already-passing case or replaced its result.'
    }
    Invoke-Button $Process $Window $problemsName
    $problems = Wait-For 'the Problems list after repairing the failed test' { Find-VisibleControl $Window $problemsListName }
    if ($null -ne (Find-ActivityRow $problems $witnessFile 'Testi')) {
        throw 'The previously failed test still appears in Problems after it passed.'
    }
    $activities = Wait-For 'the activity tab strip after test repair' { Find-VisibleControl $Window 'Dejavnosti projekta' }
    $testsTab = Wait-For 'the Tests activity tab' { Find-Control $activities 'Testi' ($controlType::TabItem) }
    Select-ListItem $testsTab
    Write-Output 'PASS Rerun Failed replaced the repaired failure, removed its diagnostic, and kept the passing row and output intact.'

    if ($VerifyCancellation) {
        $cancelledMarker = Join-Path $project 'selected-test-cancellation.txt'
        [IO.File]::WriteAllText($positivePath,
            'import "std:fs" as fs; result = fs.writeText("selected-test-cancellation.txt", "started"); assert(result.ok); while (true) {}', $utf8)
        Invoke-Button $Process $Window $runSelectedTest
        Wait-For 'the selected infinite worker to enter its loop' { Test-Path -LiteralPath $cancelledMarker -PathType Leaf } | Out-Null
        Wait-ForButtonState $Window $runSelectedTest $false
        Invoke-Button $Process $Window 'Ustavi program'
        Wait-ForButtonState $Window 'Projekt' $true
        Wait-ForButtonState $Window $runSelectedTest $true
        Assert-TestDetails $Process $Window 'SELECTED_TEST_RESULT'
        if ($null -eq (Find-ActivityRow $results $positiveTest 'Uspel') -or
            $null -eq (Find-ActivityRow $results $negativeTest 'Uspel')) {
            throw 'Cancelling the selected test replaced a previous completed result.'
        }
        Write-Output 'PASS Cancelling an unfinished selective rerun kept both previous results and the selected case output.'
    }

    [IO.File]::WriteAllText($negativePath, $negativeSource, $utf8)
    [IO.File]::WriteAllText($positivePath, $positiveSource, $utf8)
}

try {
    foreach ($directory in @($tests, $state)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
    [IO.File]::WriteAllText((Join-Path $project 'arcticc.json'), '{"dependencies":{}}', $utf8)
    [IO.File]::WriteAllText($mainPath, $mainSource, $utf8)
    [IO.File]::WriteAllText($compileInput, 'func CompileInput() { return 1; }', $utf8)
    [IO.File]::WriteAllText((Join-Path $project $syntaxFile), $syntaxSource, $utf8)
    [IO.File]::WriteAllText((Join-Path $project $layoutWarningsFile), $layoutWarningsSource, $utf8)
    [IO.File]::WriteAllText((Join-Path $tests $witnessFile), $witnessSource, $utf8)
    [IO.File]::WriteAllText($negativePath, $negativeSource, $utf8)
    [IO.File]::WriteAllText($positivePath, $positiveSource, $utf8)

    $process = Start-Editor $exe $project $state ''
    $main = Wait-For 'the activity smoke project entry' { Find-EditorWindow $process 'main.arcticc' }
    Invoke-Button $process $main $runProject
    Wait-For 'the program output channel' { Find-TextControl $process $main "ACTIVITY_PROGRAM_OUTPUT`n" } | Out-Null
    Wait-ForButtonState $main 'Projekt' $true

    Invoke-Button $process $main $runTests
    $results = Wait-For 'the Tests results list' { Find-VisibleControl $main 'Rezultati testov' }
    $failed = Wait-For 'the failed test result' { Find-ActivityRow $results $negativeTest 'Neuspel' }
    Wait-For 'the following successful test result' { Find-ActivityRow $results $positiveTest 'Uspel' } | Out-Null
    Wait-ForButtonState $main 'Projekt' $true
    Select-ListItem $failed
    $details = Wait-For 'the selected test details' { Find-VisibleControl $main $detailsName }
    Wait-For 'the runtime assertion message in the details' {
        $native::Read($process.Id, $details.Current.NativeWindowHandle).Contains('Assertion failed.')
    } | Out-Null
    Invoke-Button $process $main 'Odpri test'
    $testTab = Wait-ForSourceLocation $process $witnessFile $witnessSource 'assert'
    Write-Output 'PASS Tests shows a failed case followed by a passing case. Open Test navigates to the assertion in its imported file.'
    Test-SelectiveTestRuns $process $testTab

    $activities = Wait-For 'the activity tab strip' { Find-VisibleControl $testTab 'Dejavnosti projekta' }
    $outputTab = Wait-For 'the Output tab' { Find-Control $activities 'Izpis' ($controlType::TabItem) }
    Select-ListItem $outputTab
    $programOutput = Wait-For 'the earlier Program output after tests' { Find-TextControl $process $testTab "ACTIVITY_PROGRAM_OUTPUT`n" }
    if ($native::Read($process.Id, $programOutput.Current.NativeWindowHandle).Contains('Assertion failed.')) {
        throw 'Test details were mixed into Program output.'
    }
    Write-Output 'PASS Program output remained available in Output after Tests and did not absorb its assertion log.'

    $filter = Wait-For 'the output text filter' { Find-VisibleControl $testTab 'Filtriraj besedilo izpisa' }
    $clearFilter = 'Po' + [char]0x010D + 'isti filter izpisa'
    $native::SetEdit($process.Id, $filter.Current.NativeWindowHandle, 'activity_program_output')
    Wait-For 'matching output without the nonmatching line' {
        $transcript = $native::Read($process.Id, $programOutput.Current.NativeWindowHandle)
        $transcript.Contains('ACTIVITY_PROGRAM_OUTPUT') -and !$transcript.Contains('ACTIVITY_OUTPUT_DECOY')
    } | Out-Null
    Invoke-Button $process $testTab $clearFilter
    Wait-For 'the full retained transcript after clearing the filter' { Find-TextControl $process $testTab 'ACTIVITY_OUTPUT_DECOY' } | Out-Null
    Write-Output 'PASS Output filtered a channel case-insensitively and recovered both original lines after clearing.'

    $performance = Wait-For 'the Performance activity tab' { Find-Control $activities 'Zmogljivost' ($controlType::TabItem) }
    Select-ListItem $performance
    $measurements = Wait-For 'the local process measurements' { Find-VisibleControl $testTab 'Meritve lokalnih procesov' }
    $measuredRun = Wait-For 'a measurement for the interpreter process' { Find-ActivityRow $measurements 'activity project' 'Interpreter' }
    $metrics = Get-RowCellText $measuredRun
    if ($metrics -notmatch '\d([.,]\d+)? MiB' -or [regex]::Matches($metrics, '\d([.,]\d+)? (?:ms|s)\b').Count -lt 2) {
        throw "The interpreter process did not produce duration, CPU, and peak working set. Received '$metrics'."
    }
    Write-Output 'PASS Performance recorded the actual interpreter process duration, CPU time and peak resident memory.'

    Invoke-Button $process $testTab $problemsName
    Invoke-Button $process $testTab 'Preveri projekt'
    $syntaxTab = Open-Problem $process $testTab $syntaxFile 'Preverjanje'
    $syntaxTab = Wait-ForSourceLocation $process $syntaxFile $syntaxSource '@'
    Write-Output 'PASS Check Project reports a syntax problem in another file. Open Location lands at the exact bad token.'
    Open-Problem $process $syntaxTab $layoutWarningsFile 'Match needs two' | Out-Null
    $syntaxTab = Wait-ForSourceLocation $process $layoutWarningsFile $layoutWarningsSource 'Width'
    Write-Output 'PASS Check Project listed an incomplete constraint and opened the exact XML Width attribute.'

    $compileSyntax = "func CompileInput() {`n    return @;`n}"
    [IO.File]::WriteAllText($compileInput, $compileSyntax, $utf8)
    Invoke-Button $process $syntaxTab 'Prevedi .exe'
    $buildDialog = 'Shrani prevedeni .exe (Release ' + [char]0x00B7 + ' Any CPU)'
    $buildPath = Join-Path $project 'failed-smoke-build.exe'
    Open-PickerPath $process $buildDialog $buildPath
    Wait-ForButtonState $syntaxTab 'Projekt' $true
    Open-Problem $process $syntaxTab 'compile-input.arcticc' 'Gradnja'
    $compileTab = Wait-ForSourceLocation $process 'compile-input.arcticc' $compileSyntax '@'
    if (Test-Path -LiteralPath $buildPath) { throw 'The syntax failure unexpectedly produced an executable.' }
    Write-Output 'PASS A real native build syntax failure appears under Build in Problems and links to the failing imported source.'

    if ($VerifyCancellation) {
        $slowPath = $stopStarted.Replace('\', '/')
        [IO.File]::WriteAllText($slowTest, ('import "std:fs" as fs; result = fs.writeText("' + $slowPath +
            '", "started"); assert(result.ok); while (true) {}'), $utf8)
        Invoke-Button $process $compileTab $runTests
        Wait-For 'the infinite test to start' { Test-Path -LiteralPath $stopStarted -PathType Leaf } | Out-Null
        Invoke-Button $process $compileTab 'Ustavi program'
        Wait-ForButtonState $compileTab 'Projekt' $true
        Wait-ForButtonState $compileTab 'Ustavi program' $false
        $stoppedSummary = 'Preizkusi ustavljeni ' + [char]0x00B7 + ' uspe' + [char]0x0161 + 'ni 1, neuspe' + [char]0x0161 + 'ni 1'
        Wait-For 'the cancelled test summary and two completed cases' { Find-VisibleControl $compileTab $stoppedSummary } | Out-Null
        Write-Output 'PASS Stop cancels a test that actually entered an infinite loop and restores the IDE controls.'
    }

    $native::Close($process.Id, $compileTab.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $passed = $true
} finally {
    if ($null -ne $process) {
        if (!$process.HasExited) {
            if ($VerifyCancellation) {
                # Terminate only a child owned by this fixture if a failure interrupted the stop assertion.
                Get-CimInstance Win32_Process -Filter ('ParentProcessId=' + $process.Id) | Where-Object {
                    $_.ExecutablePath -ieq $exe -and $_.CommandLine.Contains('--test-worker') -and $_.CommandLine.Contains($scratch)
                } | ForEach-Object {
                    $worker = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
                    if ($null -ne $worker -and !$worker.HasExited) { $worker.Kill(); $null = $worker.WaitForExit(5000) }
                }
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
