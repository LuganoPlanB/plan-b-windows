#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or
    $env:REVIEWED_HEAD -notmatch '^[0-9a-f]{40}$' -or (git rev-parse HEAD) -cne $env:REVIEWED_HEAD) {
    throw 'Only the reviewed hosted draft can run this comparison.'
}
$baseline = 'f16c3eac95454d332c484b2b9c9af20555318337'
$targets = [ordered]@{ before = $baseline; after = $env:REVIEWED_HEAD }
$expected = @'
[
  {
    "count": 1000,
    "inputHash": "B17B1E636879EAC85D3CD22A7CC3A996FB0B95B85B089AEC4FEF93B18C1DE5C9",
    "orderHash": "1BD911F9B382E254BC9B026E8299927C7F90DD0391A4BDD406C7C3668B87A907"
  },
  {
    "count": 10000,
    "inputHash": "418457623EC437EE610267F3D4B9BD1B92EF7288A8BC33E33529481CD616CF1D",
    "orderHash": "8990B01890B9984EB2768B7742B28D6D68B86225173DCED45255D50E4E8F82C4"
  }
]
'@ | ConvertFrom-Json
$work = Join-Path $env:RUNNER_TEMP ('paired-' + [guid]::NewGuid().ToString('N'))
$save = Join-Path $env:GITHUB_WORKSPACE 'artifacts/draft-compare'
if ((Test-Path -LiteralPath $work) -or (Test-Path -LiteralPath $save)) { throw 'Comparison paths must be new.' }
& git merge-base --is-ancestor $baseline $env:REVIEWED_HEAD
if ($LASTEXITCODE) { throw 'Baseline is absent from this history.' }
& git worktree add --detach $work $baseline
if ($LASTEXITCODE) { throw 'Could not create a dedicated benchmark tree.' }
$rows = @()
$started = [DateTime]::UtcNow.ToString('o')
Push-Location -LiteralPath $work
try {
    foreach ($label in $targets.Keys) {
        $revision = $targets[$label]
        if ($label -ne 'before') {
            & git switch --detach $revision
            if ($LASTEXITCODE) { throw 'Failed to switch the benchmark tree.' }
        }
        $dirty = & git status --porcelain --untracked-files=all
        if ($LASTEXITCODE -or $dirty -or (& git rev-parse HEAD) -cne $revision) { throw 'Unexpected checkout state.' }
        $out = Join-Path $work "artifacts/runs/paired-$label"
        $archive = Join-Path $save $label
        New-Item -ItemType Directory -Path $archive | Out-Null
        try {
            & pwsh -NoProfile -NonInteractive -File ./scripts/Measure-FolderView.ps1 -OutputDirectory $out
            if ($LASTEXITCODE) { throw "Benchmark failed on $label" }
            $measurementBin = Join-Path $out 'build/x64/bin/CairoDesktop.FolderView.Benchmarks/release_net10.0-windows_win-x64'
            $fixture = Join-Path $work 'artifacts/benchmarks/fixtures/seed-314159'
            $insertionResult = Join-Path $out 'ingestion.json'
            & pwsh -NoProfile -NonInteractive -STA -File (Join-Path $env:GITHUB_WORKSPACE '.github/scripts/Test-DraftAsync.ps1') -Bin $measurementBin -Fixtures $fixture -Result $insertionResult
            if ($LASTEXITCODE) { throw "Incremental enumeration failed on $label" }
            $ingestion = Get-Content -LiteralPath $insertionResult -Raw | ConvertFrom-Json
            $timer = Get-Content -LiteralPath (Join-Path $out 'net10.0-windows.json') -Raw | ConvertFrom-Json
            if (!$ingestion.passed -or $ingestion.rows.Count -ne 7 -or !$ingestion.loadAsync -or $ingestion.watch -or
                $ingestion.common -cne $timer.productionSha256 -or
                $ingestion.arch -ne 'x64' -or @($ingestion.rows | Where-Object { !$_.exact -or $_.initial -ne 0 -or $_.count -ne $_.size }).Count) {
                throw 'Missing evidence for asynchronous ingestion on the same assembly.'
            }
        } finally {
            foreach ($name in 'inputs.json','commands.json','net10.0-windows.json','build-x64.log','net10.0-windows.log','dotnet-info.log','ingestion.json') {
                $f = Join-Path $out $name
                if (Test-Path -LiteralPath $f -PathType Leaf) { Copy-Item -LiteralPath $f -Destination $archive }
            }
        }
        $info = Get-Content -LiteralPath (Join-Path $archive 'inputs.json') -Raw | ConvertFrom-Json
        if ($info.head -cne $revision) { throw 'Revision mismatch.' }
        foreach ($tfm in 'net10.0-windows') {
            $report = Get-Content -LiteralPath (Join-Path $archive "$tfm.json") -Raw | ConvertFrom-Json
            if ($report.samples -ne 20 -or $report.warmups -ne 3 -or $report.seed -ne 314159 -or
                $report.configuration -ne 'Release' -or $report.results.Count -ne 2 -or
                $report.managedShell -notmatch 'Version=0[.]0[.]379[.]') { throw 'Unexpected benchmark protocol.' }
            foreach ($ref in $expected) {
                $matchesForSize = @($report.results | Where-Object count -eq $ref.count)
                if ($matchesForSize.Count -ne 1) { throw 'Missing or duplicate workload.' }
                $sample = $matchesForSize[0]
                if (!$sample.metadataReaderInstrumented -or $sample.exactSamples -ne 20 -or
                    $sample.inputHash -cne $ref.inputHash -or $sample.orderHash -cne $ref.orderHash -or
                    $sample.sourceOrderHash -notmatch '^[A-F0-9]{64}$' -or $sample.watcherEnabled) {
                    throw 'Fixture, ordering or instrumentation mismatch.'
                }
                $times = @($sample.elapsedMilliseconds | Sort-Object)
                $reads = @($sample.metadataReads)
                if ($times.Count -ne 20 -or $times[0] -le 0 -or $reads.Count -ne 20) { throw 'Invalid samples.' }
                $median = ($times[9]+$times[10])/2
                $p95 = $times[18]
                if ([Math]::Abs($median-$sample.medianMilliseconds) -gt 0.00001 -or
                    [Math]::Abs($p95-$sample.p95Milliseconds) -gt 0.00001) { throw 'Invalid statistics.' }
                if ($label -eq 'before') {
                    if (@($reads | Where-Object { $_ -le $ref.count }).Count) { throw 'Baseline read counts missing.' }
                    $ratio = $null
                } else {
                    if (@($reads | Where-Object { $_ -ne $ref.count }).Count) { throw 'One read per file was not observed.' }
                    $old = @($rows | Where-Object { $_.phase -eq 'before' -and $_.target -eq $tfm -and $_.count -eq $ref.count })
                    if ($old.Count -ne 1 -or $old[0].sourceOrder -cne $sample.sourceOrderHash -or
                        $old[0].runtime -cne $report.runtime -or $old[0].architecture -cne $report.architecture) {
                        throw 'Mismatched initial ordering, runtime or architecture.'
                    }
                    $ratio = $old[0].medianMs / $median
                }
                $row = [pscustomobject]@{ phase=$label; target=$tfm; count=$ref.count; medianMs=$median; p95Ms=$p95
                    minReads=($reads | Measure-Object -Minimum).Minimum; maxReads=($reads | Measure-Object -Maximum).Maximum
                    medianSpeedup=$ratio; sourceOrder=$sample.sourceOrderHash; runtime=$report.runtime; architecture=$report.architecture }
                $rows += $row
                Write-Host ('Paired benchmark ' + ($row | ConvertTo-Json -Compress))
            }
        }
    }
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $save) {
        @{before=$baseline;after=$env:REVIEWED_HEAD;started=$started;finished=[DateTime]::UtcNow.ToString('o');results=$rows} |
            ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $save 'paired.json')
    }
}
if ($rows.Count -ne 4 -or @($rows | Where-Object { $_.phase -eq 'after' -and $_.count -eq 1000 -and $_.medianSpeedup -lt 5 }).Count) {
    throw 'Benchmark is incomplete or missed the fivefold improvement gate.'
}
