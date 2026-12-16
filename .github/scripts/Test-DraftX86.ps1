#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or
    $env:REVIEWED_HEAD -notmatch '^[0-9a-f]{40}$' -or (git rev-parse HEAD) -cne $env:REVIEWED_HEAD) {
    throw 'This test only runs on the reviewed hosted draft.'
}
$expected = @'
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
# Official .NET 10 release metadata specifies this SDK archive and SHA-512.
# https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json
$version = '10.0.405'
$url = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x86.zip"
$hash = '4f363d3ad87362fb5fafdc24635c18bcd5ba8fe3f52942b76ae394cee0b5c002c7a21822020d55646fdc34f7840cff251396da4dd53e6d690f82b9b374f49177'
$work = Join-Path $env:RUNNER_TEMP ('dotnet-x86-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$package = Join-Path $work 'sdk.zip'
$root = Join-Path $work 'sdk'
& curl.exe -fsSL -o $package --proto '=https' --proto-redir '=https' --max-time 240 --retry 2 $url
if ($LASTEXITCODE -or (Get-FileHash -Algorithm SHA512 -LiteralPath $package).Hash -ne $hash) { throw 'SDK download or digest check failed.' }
[IO.Compression.ZipFile]::ExtractToDirectory($package, $root)
$dotnet = Join-Path $root dotnet.exe
$env:DOTNET_ROOT_X86 = $root
$env:DOTNET_ROOT = $root
$env:PATH = $root + [IO.Path]::PathSeparator + $env:PATH
$actual = & $dotnet --version
if ($LASTEXITCODE -or $actual -ne $version) { throw 'Wrong SDK version.' }
& $dotnet --info
if ($LASTEXITCODE) { throw 'Cannot query the SDK.' }
$dir = Join-Path $env:GITHUB_WORKSPACE 'artifacts/draft-x86'
if (Test-Path -LiteralPath $dir) { throw 'Use a fresh evidence directory.' }
New-Item -ItemType Directory -Path $dir | Out-Null
$meta = [ordered]@{
    started = [DateTime]::UtcNow.ToString('o')
    head = $env:REVIEWED_HEAD
    sdk = $actual
    sdkArchiveSha512 = $hash
    target = 'win-x86'
    binaryChecks = @()
    passed = $false
}
try {
    foreach ($suite in @('CairoDesktop.FolderView.Tests','Cairo Desktop.Tests')) {
        $assembly = $suite.Replace(' ','')
        $project = "Cairo Desktop/Tests/$suite/$suite.csproj"
        $output = Join-Path $work $assembly
        $shared = @($project, '-p:Platform=AnyCPU', '-p:PlatformTarget=x86', '--artifacts-path', $output)
        & $dotnet restore @shared --locked-mode
        if ($LASTEXITCODE) { throw "Locked x86 restore failed for $suite." }
        foreach ($tfm in 'net10.0-windows','net480') {
            $results = Join-Path $dir "$assembly/$tfm"
            & $dotnet test @shared -c Release -f $tfm --no-restore -r win-x86 --logger 'trx;LogFileName=tests.trx' --results-directory $results
            if ($LASTEXITCODE) { throw "Failure in $suite on $tfm." }
            $trx = Join-Path $results 'tests.trx'
            $data = ([xml](Get-Content -LiteralPath $trx -Raw)).TestRun
            $c = $data.ResultSummary.Counters
            $cases = @($data.Results.UnitTestResult)
            $missing = @($expected[$assembly] | Where-Object { $_ -cnotin $cases.testName })
            if ($data.ResultSummary.outcome -ne 'Completed' -or !$cases.Count -or $missing.Count -or
                $cases.Count -ne [int]$c.passed -or $cases.Count -ne [int]$c.total -or $cases.Count -ne [int]$c.executed -or
                [int]$c.notExecuted -ne 0 -or @($cases | Where-Object outcome -ne 'Passed').Count) {
                throw "Failed, incomplete or missing tests for $suite on $tfm."
            }
            $bin = @(Get-ChildItem -LiteralPath "$output/bin" -Filter "$assembly.dll" -Recurse -File |
                Where-Object { $_.Directory.Name -like "*$tfm*" })
            if ($bin.Count -ne 1) { throw "Expected one test assembly for $suite on $tfm." }
            foreach ($file in $bin[0].FullName,(Join-Path $bin[0].DirectoryName 'CairoDesktop.Common.dll')) {
                $stream = [IO.File]::OpenRead($file)
                try {
                    $reader = [Reflection.PortableExecutable.PEReader]::new($stream)
                    try {
                        $h = $reader.PEHeaders
                        $flags = $h.CorHeader.Flags
                        if ($h.CoffHeader.Machine.ToString() -ne 'I386' -or !($flags -band [Reflection.PortableExecutable.CorFlags]::Requires32Bit)) {
                            throw 'An assembly did not require x86.'
                        }
                        $meta.binaryChecks += @(@{ suite = $suite; tfm = $tfm; assembly = [IO.Path]::GetFileName($file)
                            sha256 = (Get-FileHash -LiteralPath $file).Hash; machine = $h.CoffHeader.Machine.ToString()
                            flags = $flags.ToString(); passed = [int]$c.passed; trxSha256 = (Get-FileHash -LiteralPath $trx).Hash })
                    } finally { $reader.Dispose() }
                } finally { $stream.Dispose() }
            }
            Write-Output "$suite on $tfm passed $($cases.Count) with x86-only production and test binaries."
        }
    }
    if ($meta.binaryChecks.Count -ne 8) { throw 'Incomplete x86 binary check matrix.' }
    $meta.passed = $true
} finally {
    $meta.finished = [DateTime]::UtcNow.ToString('o')
    $meta | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $dir 'x86.json')
}
