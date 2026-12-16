#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('x64','arm64')][string]$Architecture,
    [string]$ArtifactsDirectory = 'artifacts'
)
$ErrorActionPreference='Stop'
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne $Architecture -or
    [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString() -ne $Architecture) {
    throw "Expected a native $Architecture PowerShell process."
}
$rid = "win-$Architecture"
$run = Join-Path $ArtifactsDirectory ('draft-tests/' + [guid]::NewGuid().ToString('N'))
foreach ($suite in @(
    @{name='CairoDesktop.FolderView.Tests'; minimum=10},
    @{name='Cairo Desktop.Tests'; minimum=2}
)) {
    $project = "Cairo Desktop/Tests/$($suite.name)/$($suite.name).csproj"
    $out = Join-Path $ArtifactsDirectory "draft-build/$($suite.name)"
    $result = Join-Path $run $suite.name
    & dotnet restore $project --locked-mode --artifacts-path $out
    if ($LASTEXITCODE) { throw "Locked restore failed for $project." }
    & dotnet test $project -c Release -f net10.0-windows -r $rid --no-restore --artifacts-path $out --results-directory $result --logger 'trx;LogFileName=tests.trx'
    if ($LASTEXITCODE) { throw "Native tests failed for $project." }
    [xml]$trx = Get-Content -LiteralPath (Join-Path $result 'tests.trx') -Raw
    $summary = $trx.TestRun.ResultSummary
    $results = @($trx.TestRun.Results.UnitTestResult)
    if ($summary.outcome -ne 'Completed' -or $results.Count -lt $suite.minimum -or
        $results.Count -ne [int]$summary.Counters.total -or
        $results.Count -ne [int]$summary.Counters.executed -or
        $results.Count -ne [int]$summary.Counters.passed -or
        @($results | Where-Object outcome -ne 'Passed').Count) {
        throw "Incomplete or failed tests for $project."
    }
    Write-Output "$($suite.name) passed $($results.Count) on $rid with no skips."
}
