# Run in PowerShell 7. Both builds must already exist and use the same GCC.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [string]$Candidate = "$PSScriptRoot/../ArcticC/bin/Release/net10.0/ArcticC.dll",
    [string]$Gcc = 'gcc',
    [ValidateRange(1, 101)][int]$Rounds = 9
)
$ErrorActionPreference = 'Stop'
$Gcc = (Get-Command $Gcc -CommandType Application | Select-Object -First 1).Source
$versions = [ordered]@{
    baseline = (Get-Item -LiteralPath $Baseline).FullName
    candidate = (Get-Item -LiteralPath $Candidate).FullName
}
$numbers = (1..1000) -join ','
$body = @'
func sum(n) {
    i = 0;
    s = 0;
    while (i < n) {
        s = step(s, i);
        i = i + 1;
    }
    return s;
}
print(sum(1000000));
'@
$cases = [ordered]@{
    inline = $body.Replace('step(s, i)', '(s + i) % 1000003')
    function = "func step(s, i) { return (s + i) % 1000003; }" + [Environment]::NewLine + $body
    collections = @"
func readList(data) {
    total = 0;
    for (item : data) { total = total + item; }
    return total;
}
func readArray(data) {
    total = 0;
    for (j = 0; j < len(data); j = j + 1) { total = total + data[j]; }
    return total;
}
dataArray = [$numbers];
dataList = list();
for (entry : dataArray) { push(dataList, entry); }
totalArray = 0;
totalList = 0;
for (k = 0; k < 1000; k = k + 1) {
    totalArray = totalArray + readArray(dataArray);
    totalList = totalList + readList(dataList);
}
print(totalArray);
print(totalList);
"@
}
$folder = [IO.Directory]::CreateTempSubdirectory('arcticc-bench-').FullName
$files = [Collections.Generic.List[string]]::new()
$runs = @()
try {
    foreach ($case in $cases.Keys) {
        $source = Join-Path $folder "$case.arcticc"
        $files.Add($source)
        Set-Content -LiteralPath $source -Value $cases[$case] -Encoding utf8NoBOM
        foreach ($version in $versions.Keys) {
            $binary = Join-Path $folder "$case-$version.exe"
            $files.Add($binary)
            dotnet $versions[$version] compile $source --gcc $Gcc -o $binary | Out-Host
            if ($LASTEXITCODE) { throw "Compilation failed for $binary" }
            $runs += [pscustomobject]@{
                Case = $case
                Version = $version
                Binary = $binary
                Expected = if ($case -eq 'collections') { '500500000500500000' } else { '6' }
                Samples = [Collections.Generic.List[double]]::new()
            }
        }
    }

    $random = [Random]::new(631)
    for ($i = 0; $i -le $Rounds; $i++) {
        foreach ($run in ($runs | Sort-Object { $random.Next() })) {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $actual = & $run.Binary
            $watch.Stop()
            if ($LASTEXITCODE -ne 0 -or ($actual -join '') -cne $run.Expected) {
                throw "Incorrect result for $($run.Binary)"
            }
            if ($i -gt 0) { $run.Samples.Add($watch.Elapsed.TotalMilliseconds) }
        }
    }
    foreach ($run in $runs) {
        $sorted = @($run.Samples | Sort-Object)
        $middle = [int][Math]::Floor($Rounds / 2)
        $other = $Rounds - $middle - 1
        [pscustomobject]@{
            Case = $run.Case
            Version = $run.Version
            Rounds = $Rounds
            MedianMs = [Math]::Round(($sorted[$middle] + $sorted[$other]) / 2, 2)
            SamplesMs = ($run.Samples -join ' ')
        }
    }
} finally {
    foreach ($file in $files) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($folder)
}
