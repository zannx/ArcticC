#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $IdePath,
    [string] $NativeToolchainDirectory,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
    $forward = @('-IdePath', $exe, '-TimeoutSeconds', $TimeoutSeconds)
    if ($NativeToolchainDirectory) { $forward += @('-NativeToolchainDirectory', $NativeToolchainDirectory) }
    & $windowsPowerShell -NoProfile -STA -File $PSCommandPath @forward
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'IdeSmokeSupport.ps1')

$runProject = 'Za' + [char]0x017E + 'eni projekt'
$runCurrent = 'Za' + [char]0x017E + 'eni trenutno datoteko'
$chooserTitle = 'ArcticC IDE ' + [char]0x00B7 + ' Projekti'
$profilesTitle = 'Profili zagona'
$profileQueryName = 'Poi' + [char]0x0161 + [char]0x010D + 'i profil ali ukaz'
$profileTargetName = 'Na' + [char]0x010D + 'in zagona profila'

function Choose-RunProfileAction($Process, $Window, [string] $Action) {
    Invoke-Button $Process $Window $profilesTitle
    $picker = Wait-For 'the run-profile picker' { Find-Window $Process $profilesTitle }
    $query = Wait-For 'the run-profile search field' { Find-Control $picker $profileQueryName ($controlType::Edit) }
    $handle = $query.Current.NativeWindowHandle
    $native::SetEdit($Process.Id, $handle, $Action)
    $native::PressKey($Process.Id, $handle, 0x0D, 0x1C) # VK_RETURN
}

function Select-RunProfileOption($Process, $Dialog, [string] $Caption, [string] $Value) {
    $selector = Wait-For "the '$Caption' profile selector" {
        $candidate = Find-Control $Dialog $Caption ($controlType::ComboBox)
        if ($null -ne $candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    $expand = $selector.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    try {
        $item = Wait-For "the '$Value' option in '$Caption'" {
            $candidate = Find-Control $selector $Value ($controlType::ListItem)
            if ($null -ne $candidate) { return $candidate }

            # A native WinForms dropdown can expose its list as a separate desktop child.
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
    Wait-For "the '$Value' profile option to be active" {
        $native::Read($Process.Id, $selector.Current.NativeWindowHandle) -ceq $Value
    } | Out-Null
}

function New-SmokeRunProfile($Process, $Window, [System.Collections.IDictionary] $Fields,
    [System.Collections.IDictionary] $Options = @{}) {
    Choose-RunProfileAction $Process $Window 'Nov profil zagona'
    $dialog = Wait-For 'the new run profile dialog' { Find-Window $Process 'Nov profil zagona' }
    foreach ($caption in $Options.Keys) {
        Select-RunProfileOption $Process $dialog $caption $Options[$caption]
    }
    foreach ($caption in $Fields.Keys) {
        $field = Wait-For "the '$caption' run profile field" { Find-Control $dialog $caption ($controlType::Edit) }
        $native::SetEdit($Process.Id, $field.Current.NativeWindowHandle, $Fields[$caption])
    }
    Invoke-Button $Process $dialog 'Shrani profil'
    Wait-For 'the profile editor to close after saving' { $null -eq (Find-Window $Process 'Nov profil zagona') } | Out-Null
    $selectedStatus = 'Profil zagona ' + [char]0x00B7 + ' ' + $Fields['Ime profila']
    Wait-For 'automatic selection of the saved run profile' { Find-Control $Window $selectedStatus ($controlType::Text) } | Out-Null
}

function Invoke-ProjectRunShortcut($Process, $Window, [string] $ActiveSourceText) {
    $sourceField = Wait-For 'the active source control for F5' { Find-TextControl $Process $Window $ActiveSourceText }
    $native::PressKey($Process.Id, $sourceField.Current.NativeWindowHandle, 0x74, 0x3F) # VK_F5
}

function Assert-ProfileRunOutput($Process, $Window, [string] $ActiveSourceText, [string] $ExpectedOutput) {
    Invoke-ProjectRunShortcut $Process $Window $ActiveSourceText
    Wait-For 'the expected profile-run output' { Find-TextControl $Process $Window $ExpectedOutput } | Out-Null
    Invoke-Button $Process $Window 'Ustavi program'
    Wait-ForButtonState $Window 'Projekt' $true
}

$exe = (Resolve-Path -LiteralPath $IdePath).ProviderPath
if ([IO.Path]::GetFileName($exe) -ine 'ArcticC.Ide.exe') { throw 'Pass the path to the built ArcticC.Ide.exe.' }
$toolchain = ''
if ($NativeToolchainDirectory) {
    $toolchain = (Resolve-Path -LiteralPath $NativeToolchainDirectory).ProviderPath
    foreach ($tool in @('gcc.exe', 'gdb.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $toolchain $tool) -PathType Leaf)) { throw "Missing $tool in $toolchain." }
    }
}
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = [IO.Path]::Combine($temporaryRoot, 'arcticc-ide-project-run-smoke-' + [Guid]::NewGuid().ToString('N'))
$alpha = Join-Path $scratch 'alpha project'
$alphaSource = Join-Path $alpha 'src'
$alphaProfileWork = Join-Path $alpha 'profile work'
$alphaTests = Join-Path $alpha 'tests'
$suiteRelative = 'qa profile suite'
$alphaSuite = Join-Path $alpha $suiteRelative
$suiteWitness = Join-Path $alpha 'named-suite-ran.txt'
$defaultTestsWitness = Join-Path $alpha 'default-tests-ran.txt'
$profileEntry = Join-Path $alphaSource 'profile-entry.arcticc'
$profileName = 'Preizkus argumentov'
$profileArguments = [string[]]@('Ana Novak', '', '--izpis', ('r' + [char]0x010D + 'n'), 'C:\mapa s presledkom\', '"navedek"')
$argumentJson = ConvertTo-Json -InputObject $profileArguments -Compress
$profileOutput = 'PROFILE_ENTRY:PROFILE_WORK_OK:6:[' + ($profileArguments -join '][') + "]`n"
$beta = Join-Path $scratch 'beta project'
$foreignProject = Join-Path $scratch 'freestanding diagnostics'
$state = Join-Path $scratch 'state'
$helper = Join-Path $alphaSource 'helper.arcticc'
$betaProbe = Join-Path $beta 'inspect.arcticc'
$foreignSource = Join-Path $foreignProject 'program.arcticc'
$alphaManifest = Join-Path $alpha 'arcticc.json'
$betaManifest = Join-Path $beta 'arcticc.json'
$betaMarker = 'PROJECT_BETA_MAIN'
$alphaOutput = "PROJECT_ALPHA_MAIN:ROOT_OK`nPROJECT_ALPHA_ARGS:0`n"
$helperOriginal = 'print("HELPER_DISK\n");' + "`n"
$helperDraftMarker = 'HELPER_UNSAVED_BUFFER'
$helperDraft = 'import "std:fs" as fs; result = fs.readText("profile-file.txt"); print("' + $helperDraftMarker + ':" + result.text + "\n");' + "`n"
$process = $null
$passed = $false

try {
    foreach ($directory in @($alphaSource, $alphaProfileWork, $alphaTests, $alphaSuite, $beta, $foreignProject, $state)) {
        [IO.Directory]::CreateDirectory($directory) | Out-Null
    }
    [IO.File]::WriteAllText($alphaManifest, '{"dependencies":{}}', $utf8)
    [IO.File]::WriteAllText($betaManifest, '{"dependencies":{}}', $utf8)
    [IO.File]::WriteAllText((Join-Path $foreignProject 'arcticc.json'), '{"target":"freestanding","dependencies":{}}', $utf8)
    [IO.File]::WriteAllText($foreignSource, 'import "std:json" as json;' + "`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaSource 'main.arcticc'), @'
import "std:fs" as fs;
result = fs.readText("profile-root.txt");
print("PROJECT_ALPHA_MAIN:" + result.text + "\n");
print("PROJECT_ALPHA_ARGS:");
print(len(args()));
print("\n");
readLine();
'@, $utf8)
    [IO.File]::WriteAllText($profileEntry, @'
import "std:fs" as fs;
marker = fs.readText("profile-marker.txt");
values = args();
print("PROFILE_ENTRY:" + marker.text + ":");
print(len(values));
print(":");
for (i = 0; i < len(values); i = i + 1) {
    print("[");
    print(values[i]);
    print("]");
}
print("\n");
readLine();
'@, $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaProfileWork 'profile-marker.txt'), 'PROFILE_WORK_OK', $utf8)
    [IO.File]::WriteAllText((Join-Path $alpha 'profile-marker.txt'), 'WRONG_PROJECT_ROOT', $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaSource 'profile-marker.txt'), 'WRONG_SOURCE_DIRECTORY', $utf8)
    [IO.File]::WriteAllText((Join-Path $alpha 'profile-root.txt'), 'ROOT_OK', $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaSource 'profile-file.txt'), 'FILE_OK', $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaSuite 'inside.test.arcticc'), @'
import "std:fs" as fs;
result = fs.writeText("named-suite-ran.txt", "SUITE_ROOT_OK");
assert(result.ok);
'@, $utf8)
    [IO.File]::WriteAllText((Join-Path $alphaTests 'exclude.test.arcticc'), @'
import "std:fs" as fs;
result = fs.writeText("default-tests-ran.txt", "UNEXPECTED");
assert(result.ok);
'@, $utf8)
    [IO.File]::WriteAllText((Join-Path $beta 'main.arcticc'), 'print("' + $betaMarker + '\n"); readLine();' + "`n", $utf8)
    [IO.File]::WriteAllText($helper, $helperOriginal, $utf8)

    $process = Start-Editor $exe $alpha $state $toolchain
    $main = Wait-For 'the first project startup tab' { Find-EditorWindow $process 'main.arcticc' }
    Open-File $process $main $helper
    $tab = Wait-For 'the helper tab' { Find-EditorWindow $process 'helper.arcticc' }

    Invoke-Button $process $tab 'Prevedi .exe'
    $buildCaption = 'Shrani prevedeni .exe (Release ' + [char]0x00B7 + ' Any CPU)'
    $buildDialog = Wait-For 'the project build output dialog' { Find-Window $process $buildCaption }
    $fileNameField = Find-FilenameField $buildDialog
    $suggestion = $native::Read($process.Id, $fileNameField.Current.NativeWindowHandle)
    if ($suggestion -cne 'main.exe' -and $suggestion -cne 'main') { throw "Project build suggested '$suggestion' instead of main.exe." }
    $native::ClickNativeDialogButton($process.Id, $buildDialog.Current.NativeWindowHandle, 2) # IDCANCEL
    Wait-For 'the project build dialog to cancel' { $null -eq (Find-Window $process $buildCaption) } | Out-Null
    $tab = Wait-For 'the helper tab after cancelling build' { Find-EditorWindow $process 'helper.arcticc' }
    Write-Output 'PASS Project build proposed main.exe while the helper was active. The dialog was cancelled before compilation.'

    $editor = Wait-For 'the helper source control' { Find-TextControl $process $tab 'HELPER_DISK' }
    $native::ReplaceEditor($process.Id, $editor.Current.NativeWindowHandle, $helperDraft)
    $tab = Wait-For 'the unsaved helper tab' { Find-EditorWindow $process 'helper.arcticc' -Dirty }

    Invoke-Button $process $tab $runProject
    Wait-For 'root-relative output from src/main.arcticc while the helper is active' { Find-TextControl $process $tab $alphaOutput } | Out-Null
    Wait-For 'the helper tab to remain selected' { Find-EditorWindow $process 'helper.arcticc' -Dirty } | Out-Null
    Wait-ForButtonState $tab 'Projekt' $false
    Wait-ForButtonState $tab 'Odpri mapo' $false
    Invoke-Button $process $tab 'Ustavi program'
    Wait-ForButtonState $tab 'Projekt' $true
    Wait-ForButtonState $tab 'Odpri mapo' $true
    Write-Output 'PASS Project run used src/main.arcticc from the project root without selecting it. Project switching was disabled while the program awaited input.'

    Invoke-Button $process $tab $runCurrent
    Wait-For 'file-relative output from the unsaved current helper' { Find-TextControl $process $tab ($helperDraftMarker + ":FILE_OK`n") } | Out-Null
    Wait-ForButtonState $tab 'Projekt' $true
    if ([IO.File]::ReadAllText($helper) -cne $helperOriginal) { throw 'Running the helper rewrote its saved file.' }
    Write-Output 'PASS Current-file run executed the unsaved helper from its own directory and kept the disk file intact.'

    Open-File $process $tab $alphaManifest
    $manifestTab = Wait-For 'the selected project manifest tab' { Find-EditorWindow $process 'arcticc.json' }
    Invoke-Button $process $manifestTab $runProject
    Wait-For 'output from main.arcticc while the manifest is active' { Find-TextControl $process $manifestTab $alphaOutput } | Out-Null
    Wait-For 'the manifest tab to remain selected' { Find-EditorWindow $process 'arcticc.json' } | Out-Null
    Invoke-Button $process $manifestTab 'Ustavi program'
    Wait-ForButtonState $manifestTab 'Projekt' $true
    Wait-ForButtonState $manifestTab $runCurrent $false
    Write-Output 'PASS Running from the manifest still executed main.arcticc and left the manifest tab selected.'

    New-SmokeRunProfile $process $manifestTab ([ordered]@{
        'Ime profila' = $profileName
        'Zagonska datoteka profila' = 'src/profile-entry.arcticc'
        'Delovna mapa profila' = 'profile work'
        'Argumenti profila' = $argumentJson
    })
    Assert-ProfileRunOutput $process $manifestTab 'dependencies' $profileOutput
    $manifestTab = Wait-For 'the manifest tab after running the profile' { Find-EditorWindow $process 'arcticc.json' }
    Write-Output 'PASS F5 used the selected entry, separate working directory and exact JSON arguments while the manifest tab remained active.'

    Invoke-Button $process $manifestTab 'Projekt'
    $chooser = Wait-For 'the available project chooser' { Find-Window $process $chooserTitle }
    Invoke-Button $process $chooser 'Odpri projekt'
    Open-PickerPath $process 'Odpri projekt ArcticC' $betaManifest
    $betaTab = Wait-For 'the second project startup tab' { Find-EditorWindow $process 'main.arcticc' }
    Wait-For 'the second project source' { Find-TextControl $process $betaTab $betaMarker } | Out-Null
    Invoke-Button $process $betaTab $runProject
    Wait-For 'output from the second startup source' { Find-TextControl $process $betaTab ($betaMarker + "`n") } | Out-Null
    Invoke-Button $process $betaTab 'Ustavi program'
    Wait-ForButtonState $betaTab 'Projekt' $true

    if ($toolchain) {
        [IO.File]::WriteAllText($betaProbe, 'print("NOT_THE_PROJECT_ENTRY\n");' + "`n", $utf8)
        Open-File $process $betaTab $betaProbe
        $probeTab = Wait-For 'the non-startup native debug fixture tab' { Find-EditorWindow $process 'inspect.arcticc' }
        Invoke-Button $process $probeTab ('Razhro' + [char]0x0161 + [char]0x010D + 'i program')
        $betaTab = Wait-For 'the project startup tab selected for debugging' { Find-EditorWindow $process 'main.arcticc' }
        Wait-ForButtonState $betaTab 'Nadaljuj izvajanje' $true
        Invoke-Button $process $betaTab 'Ustavi program'
        Wait-ForButtonState $betaTab 'Projekt' $true
        Write-Output 'PASS Native debug started from a non-startup tab, selected the project main.arcticc and paused under GDB.'
    }

    Open-File $process $betaTab $foreignSource
    $foreignTab = Wait-For 'the freestanding file outside the selected project' { Find-EditorWindow $process 'program.arcticc' }
    $errorName = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Napaka v izvorni kodi')
    Wait-For 'the diagnostic identified by the file-owned freestanding project' {
        $diagnostic = $foreignTab.FindFirst($scope::Descendants, $errorName)
        if ($null -ne $diagnostic -and !$diagnostic.Current.IsOffscreen -and $diagnostic.Current.NativeWindowHandle -ne 0) {
            $message = $native::Read($process.Id, $diagnostic.Current.NativeWindowHandle)
            $message.Contains('Freestanding target:') -and $message.Contains('std:json')
        }
    } | Out-Null
    Invoke-Button $process $foreignTab $runProject
    Wait-ForButtonState $foreignTab 'Projekt' $false
    Wait-For 'the second project to run while the foreign file is selected' { Find-TextControl $process $foreignTab ($betaMarker + "`n") } | Out-Null
    Wait-For 'the foreign file to remain selected' { Find-EditorWindow $process 'program.arcticc' } | Out-Null
    Invoke-Button $process $foreignTab 'Ustavi program'
    Wait-ForButtonState $foreignTab 'Projekt' $true
    Write-Output 'PASS The loose file used its own freestanding diagnostics while the selected hosted project remained the run target.'

    Open-File $process $foreignTab $betaManifest
    $betaManifestTab = Wait-For 'the beta manifest' { Find-EditorWindow $process 'arcticc.json' }
    $manifestEditor = Wait-For 'the beta manifest source' { Find-TextControl $process $betaManifestTab 'dependencies' }
    $newTarget = '{"target":"freestanding","dependencies":{}}'
    $native::ReplaceEditor($process.Id, $manifestEditor.Current.NativeWindowHandle, $newTarget)
    $betaManifestTab = Wait-For 'the unsaved beta target change' { Find-EditorWindow $process 'arcticc.json' -Dirty }
    Invoke-Button $process $betaManifestTab 'Prevedi .exe'
    $saveInput = Wait-For 'the project input save prompt' { Find-Window $process 'ArcticC IDE' }
    $native::ClickNativeDialogButton($process.Id, $saveInput.Current.NativeWindowHandle, 6) # IDYES
    $targetChanged = Wait-For 'the changed-target warning' { Find-Window $process 'Gradnja programa' }
    $native::Close($process.Id, $targetChanged.Current.NativeWindowHandle)
    Wait-For 'the changed-target warning to dismiss' { $null -eq (Find-Window $process 'Gradnja programa') } | Out-Null
    $betaManifestTab = Wait-For 'the saved beta target change' { Find-EditorWindow $process 'arcticc.json' }
    Wait-ForButtonState $betaManifestTab 'Zgradi sliko OS' $true
    if ([IO.File]::ReadAllText($betaManifest) -cne $newTarget -or (Find-Window $process $buildCaption)) {
        throw 'Saving a target change should return before offering native .exe output.'
    }
    Write-Output 'PASS Saving a manifest target change during a native build request stopped the stale build and switched the action to OS image.'

    Open-File $process $betaManifestTab $helper
    $tab = Wait-For 'the prior helper tab with its unsaved mark' { Find-EditorWindow $process 'helper.arcticc' -Dirty }
    Wait-For 'the prior unsaved helper text after switching projects' { Find-TextControl $process $tab $helperDraftMarker } | Out-Null
    if ([IO.File]::ReadAllText($helper) -cne $helperOriginal) { throw 'Switching projects rewrote the helper file.' }
    Write-Output 'PASS The normal project chooser switched the run target and preserved the old unsaved helper tab.'

    $native::Close($process.Id, $tab.Current.NativeWindowHandle)
    $discard = Wait-For 'the close prompt for the scratch helper' { Find-Window $process 'ArcticC IDE' }
    $native::ClickNativeDialogButton($process.Id, $discard.Current.NativeWindowHandle, 7) # IDNO
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The IDE did not close normally.' }
    $process.Dispose()
    $process = $null

    $process = Start-Editor $exe $alpha $state $toolchain
    $reopened = Wait-For 'the startup tab in the restarted IDE' { Find-EditorWindow $process 'main.arcticc' }
    Assert-ProfileRunOutput $process $reopened 'PROJECT_ALPHA_MAIN' $profileOutput
    Write-Output 'PASS The selected run profile and all arguments were restored after restarting the IDE.'

    Choose-RunProfileAction $process $reopened 'Privzeti zagon'
    Wait-For 'the default profile picker to close' { $null -eq (Find-Window $process $profilesTitle) } | Out-Null
    $defaultStatus = 'Profil zagona ' + [char]0x00B7 + ' Privzeti zagon'
    Wait-For 'selection of the default run target' { Find-Control $reopened $defaultStatus ($controlType::Text) } | Out-Null
    Assert-ProfileRunOutput $process $reopened 'PROJECT_ALPHA_MAIN' $alphaOutput
    Write-Output 'PASS Selecting the default run again restored src/main.arcticc, the project root and an empty argument list.'

    New-SmokeRunProfile $process $reopened ([ordered]@{
        'Ime profila' = 'Izbrana testna zbirka'
        'Zagonska datoteka profila' = $suiteRelative
    }) ([ordered]@{ $profileTargetName = 'Testi' })
    Invoke-ProjectRunShortcut $process $reopened 'PROJECT_ALPHA_MAIN'
    Wait-For 'the named suite marker in the project working directory' { Test-Path -LiteralPath $suiteWitness -PathType Leaf } | Out-Null
    $suiteSummary = 'Testna zbirka kon' + [char]0x010D + 'ana ' + [char]0x00B7 + ' uspe' + [char]0x0161 + 'ni 1, neuspe' + [char]0x0161 + 'ni 0'
    $suiteStatus = [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, $suiteSummary)
    Wait-For 'the successful completion of the named test suite' {
        $reopened.FindFirst($scope::Descendants, $suiteStatus)
    } | Out-Null
    Wait-ForButtonState $reopened 'Projekt' $true
    if ([IO.File]::ReadAllText($suiteWitness) -cne 'SUITE_ROOT_OK' -or (Test-Path -LiteralPath $defaultTestsWitness)) {
        throw 'F5 did not restrict the selected Test profile to its suite in the project working directory.'
    }
    Wait-For 'startup tab remains selected after named suite' { Find-EditorWindow $process 'main.arcticc' } | Out-Null
    Write-Output 'PASS F5 ran only the chosen project-relative Test profile suite from the project root.'

    New-SmokeRunProfile $process $reopened ([ordered]@{
        'Ime profila' = 'Prevedi profil Debug x64'
        'Zagonska datoteka profila' = 'src/profile-entry.arcticc'
    }) ([ordered]@{
        $profileTargetName = 'Gradnja .exe'
        'Konfiguracija profila' = 'Debug'
        'Platforma profila' = 'x64'
    })
    Invoke-ProjectRunShortcut $process $reopened 'PROJECT_ALPHA_MAIN'
    $profileBuildCaption = 'Shrani prevedeni .exe (Debug ' + [char]0x00B7 + ' x64)'
    $profileBuildDialog = Wait-For 'the named Debug x64 build output dialog' { Find-Window $process $profileBuildCaption }
    $profileBuildName = Find-FilenameField $profileBuildDialog
    $suggestion = [IO.Path]::GetFileName($native::Read($process.Id, $profileBuildName.Current.NativeWindowHandle))
    if ($suggestion -cne 'profile-entry-debug-x64.exe' -and $suggestion -cne 'profile-entry-debug-x64') {
        throw "The named Debug x64 build suggested '$suggestion' instead of profile-entry-debug-x64.exe."
    }
    $native::ClickNativeDialogButton($process.Id, $profileBuildDialog.Current.NativeWindowHandle, 2) # IDCANCEL
    Wait-For 'the named build output dialog to cancel' { $null -eq (Find-Window $process $profileBuildCaption) } | Out-Null
    Wait-For 'the startup tab after cancelling the profile build' { Find-EditorWindow $process 'main.arcticc' } | Out-Null
    Wait-ForButtonState $reopened 'Ustavi program' $false
    if (@(Get-ChildItem -LiteralPath $alpha -Filter '*.exe' -File -Recurse).Count -ne 0) {
        throw 'Cancelling the named build output dialog wrote an executable.'
    }
    Write-Output 'PASS F5 used the named build entry, Debug and x64, and cancelling its output dialog wrote no executable.'

    if ($toolchain) {
        $debugEntry = Join-Path $alphaSource 'debug-profile-entry.arcticc'
        $debugSource = @'
import "std:fs" as fs;
marker = fs.readText("profile-marker.txt");
values = args();
print("NAMED_GDB:" + marker.text + ":[" + values[0] + "][" + values[1] + "][" + values[2] + "][" + values[3] + "]\n");
readLine();
'@
        [IO.File]::WriteAllText($debugEntry, $debugSource, $utf8)
        $debugValues = [string[]]@('argument one', '', 'C:\folder with spaces\', '"quoted"')
        $debugTarget = 'Razhro' + [char]0x0161 + [char]0x010D + 'evanje z GDB'
        New-SmokeRunProfile $process $reopened ([ordered]@{
            'Ime profila' = 'GDB z argumenti'
            'Zagonska datoteka profila' = 'src/debug-profile-entry.arcticc'
            'Delovna mapa profila' = 'profile work'
            'Argumenti profila' = ConvertTo-Json -InputObject $debugValues -Compress
        }) ([ordered]@{ $profileTargetName = $debugTarget; 'Platforma profila' = 'x64' })
        Invoke-ProjectRunShortcut $process $reopened 'PROJECT_ALPHA_MAIN'
        $debugTab = Wait-For 'the named debugger entry tab' { Find-EditorWindow $process 'debug-profile-entry.arcticc' }
        Wait-ForButtonState $debugTab 'Nadaljuj izvajanje' $true
        Invoke-Button $process $debugTab 'Nadaljuj izvajanje'
        $debugOutput = 'NAMED_GDB:PROFILE_WORK_OK:[' + ($debugValues -join '][') + "]`n"
        Wait-For 'exact native debug arguments and working directory' { Find-TextControl $process $debugTab $debugOutput } | Out-Null
        Invoke-Button $process $debugTab 'Ustavi program'
        Wait-ForButtonState $debugTab 'Projekt' $true
        $reopened = $debugTab
        Write-Output 'PASS F5 started the named x64 GDB profile and passed the selected entry, working directory and exact arguments.'
    }

    $native::Close($process.Id, $reopened.Current.NativeWindowHandle)
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'The restarted IDE did not close normally.' }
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
