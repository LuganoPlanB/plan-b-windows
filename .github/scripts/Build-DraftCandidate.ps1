#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$current=$env:REVIEWED_HEAD
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or $env:GITHUB_BASE_REF -ne 'feat/sort-newest-first' -or
    $current -notmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $current) {
    throw 'Use the reviewed Windows draft job.'
}
$common = Join-Path $env:GITHUB_WORKSPACE 'artifacts'
if ((Test-Path -LiteralPath $common)) { throw 'Candidate build must be fresh.' }
$proof = Join-Path $common 'hosted-desktop/build'
New-Item -ItemType Directory -Path $proof | Out-Null
$versions = [ordered]@{
    after = @{root=$env:GITHUB_WORKSPACE; commit=$current; out=$common}
}
$observations=@()
foreach ($key in $versions.Keys) {
    $entry=$versions[$key]
    Push-Location -LiteralPath $entry.root
    try {
        $status=& git status --porcelain --untracked-files=all
        if($LASTEXITCODE -or $status -or (git rev-parse HEAD) -cne $entry.commit){throw "Wrong input tree for $key."}
        & pwsh -NoProfile -NonInteractive -File ./build.ps1 -Target Build -Profile x64 -ArtifactsDirectory $entry.out
        if($LASTEXITCODE){throw "Build failed for $key."}
        $summaries=@(Get-ChildItem -LiteralPath (Join-Path $entry.out 'runs') -Filter 'summary.json' -File -Recurse)
        if ($summaries.Count -ne 1) {throw 'Need one build summary.'}
        $summary=Get-Content -LiteralPath $summaries[0].FullName -Raw|ConvertFrom-Json
        if (!$summary.succeeded -or $summary.profile -cne 'x64' -or $summary.target -cne 'Build' -or
            @($summary.commands|Where-Object exit -ne 0).Count -or
            @($summary.commands|Where-Object { $_.arguments[0] -eq 'build' -and $_.arguments -contains 'Release' -and $_.arguments -contains 'net10.0-windows'}).Count -ne 1) {
            throw 'Invalid build summary.'
        }
        $bin=Join-Path $entry.out 'build/x64/bin/Cairo Desktop/release_net10.0-windows_win-x64'
        $deps=Join-Path $bin 'CairoDesktop.deps.json'
        if ((Get-ChildItem -LiteralPath $bin -Filter '*WinSparkle*' -Recurse -File) -or
            (Get-Content -LiteralPath $deps -Raw) -match 'WinSparkle') {
            throw 'The application still ships the upstream updater.'
        }
        $hashes=[ordered]@{}
        foreach ($file in 'CairoDesktop.exe','CairoDesktop.dll','CairoDesktop.deps.json','CairoDesktop.DynamicDesktop.dll','CairoDesktop.Common.dll','CairoDesktop.MenuBar.dll','CairoDesktop.Infrastructure.dll','CairoDesktop.Application.dll','ManagedShell.ShellFolders.dll') {
            $path=Join-Path $bin $file
            $hashes[$file]=(Get-FileHash -LiteralPath $path).Hash
        }
        $hashes['Cairo.xaml']=(Get-FileHash -LiteralPath 'Cairo Desktop/Cairo Desktop/Themes/Cairo.xaml').Hash
        $observations += [pscustomobject]@{phase=$key; revision=$entry.commit; updaterPayloadAbsent=$true; sha256=$hashes; sdk=$summary.sdk;
            command='pwsh -NoProfile -NonInteractive -File ./build.ps1 -Target Build -Profile x64 -ArtifactsDirectory <isolated output>'
            startedUtc=$summary.startedAt; endedUtc=$summary.finishedAt}
        Copy-Item -LiteralPath $summaries[0].FullName -Destination (Join-Path $proof "$key-summary.json")
        "CAIRO_$($key.ToUpperInvariant())_BIN=$bin" | Out-File -LiteralPath $env:GITHUB_ENV -Append -Encoding utf8
        Write-Host "Desktop candidate build $key $($entry.commit) Common $($hashes['CairoDesktop.Common.dll'])"
    } finally {
        Pop-Location
    }
}
$observations|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $proof 'candidate-build.json')
