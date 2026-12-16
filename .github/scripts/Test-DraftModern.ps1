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
$verified = @'
{
  "CairoDesktop.FolderView.Tests": [
    "CairoDesktop.Tests.FolderViewTests.AddedAndResetItemsContinueToReceiveTimestampUpdates",
    "CairoDesktop.Tests.FolderViewTests.EqualTimestampsAreSortedByName",
    "CairoDesktop.Tests.FolderViewTests.ExistingFileWatcherRemovesDeletedItems",
    "CairoDesktop.Tests.FolderViewTests.ExistingFileWatcherResortsTheViewAfterAWrite",
    "CairoDesktop.Tests.FolderViewTests.ExistingFileWatcherUpdatesRenamedItemsWithoutLosingOrder",
    "CairoDesktop.Tests.FolderViewTests.FilesAndDirectoriesAreSortedByTimeBeforeName",
    "CairoDesktop.Tests.FolderViewTests.MetadataReaderSeamCountsRealRefreshReadsWithoutChangingOrder",
    "CairoDesktop.Tests.FolderViewTests.MissingFilesSortLastAndRecreatedPathsUseTheirNewTimestamp",
    "CairoDesktop.Tests.FolderViewTests.NullLocationProducesAnEmptyView",
    "CairoDesktop.Tests.FolderViewTests.RefreshReadsNewTimestampsInsteadOfCachedDates",
    "CairoDesktop.Tests.FolderViewTests.ShellRefreshResortsEvenWhenTheNameIsUnchanged(workerThread: False)",
    "CairoDesktop.Tests.FolderViewTests.ShellRefreshResortsEvenWhenTheNameIsUnchanged(workerThread: True)",
    "CairoDesktop.Tests.FolderViewTests.TwoViewsOfTheSameFolderHaveIndependentSorting",
    "CairoDesktop.Tests.FolderViewTests.UnavailableMetadataSortsLastThenByUnchangedDisplayName(failure: 0)",
    "CairoDesktop.Tests.FolderViewTests.UnavailableMetadataSortsLastThenByUnchangedDisplayName(failure: 1)",
    "CairoDesktop.Tests.FolderViewTests.UnavailableMetadataSortsLastThenByUnchangedDisplayName(failure: 2)"
  ],
  "CairoDesktop.Tests": [
    "CairoDesktop.Tests.CommandLineParserTests.ParsesSwitchesQuotedValuesAndCaseInsensitiveNames",
    "CairoDesktop.Tests.CommandLineParserTests.ReparseReplacesPreviousArgumentsAndKeepsFirstDuplicate"
  ]
}
'@ | ConvertFrom-Json -AsHashtable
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
    $missing = @($verified[$suite.name.Replace(' ','')] | Where-Object { $_ -cnotin $results.testName })
    if ($missing.Count -or $summary.outcome -ne 'Completed' -or $results.Count -lt $suite.minimum -or
        $results.Count -ne [int]$summary.Counters.total -or
        $results.Count -ne [int]$summary.Counters.executed -or
        $results.Count -ne [int]$summary.Counters.passed -or
        @($results | Where-Object outcome -ne 'Passed').Count) {
        throw "Incomplete or failed tests for $project."
    }
    Write-Output "$($suite.name) passed $($results.Count) on $rid with no skips."
}
