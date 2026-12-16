#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$baseline='f16c3eac95454d332c484b2b9c9af20555318337'
$current=$env:REVIEWED_HEAD
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or $env:GITHUB_BASE_REF -ne 'feat/sort-newest-first' -or
    $current -notmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $current) {
    throw 'Use the reviewed Windows draft job.'
}
& git merge-base --is-ancestor $baseline $current
if ($LASTEXITCODE -or $baseline -eq $current) {throw 'Expected a separate reviewed baseline in this history.'}
$common = Join-Path $env:GITHUB_WORKSPACE 'artifacts'
$source = Join-Path $env:RUNNER_TEMP ('compare-' + [guid]::NewGuid().ToString('N').Substring(0,12))
if ((Test-Path -LiteralPath $source) -or (Test-Path -LiteralPath $common)) {throw 'Pair build must be fresh.'}
& git worktree add --detach $source $baseline
if ($LASTEXITCODE) {throw 'Unable to check out the reference tree.'}
$proof = Join-Path $common 'hosted-desktop/build'
New-Item -ItemType Directory -Path $proof | Out-Null
$versions = [ordered]@{
    before = @{root=$source; commit=$baseline; out=(Join-Path $common 'reference')}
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
        $hashes=[ordered]@{}
        foreach ($file in 'CairoDesktop.exe','CairoDesktop.dll','CairoDesktop.DynamicDesktop.dll','CairoDesktop.Common.dll','CairoDesktop.MenuBar.dll','ManagedShell.ShellFolders.dll') {
            $path=Join-Path $bin $file
            $hashes[$file]=(Get-FileHash -LiteralPath $path).Hash
        }
        $hashes['Cairo.xaml']=(Get-FileHash -LiteralPath 'Cairo Desktop/Cairo Desktop/Themes/Cairo.xaml').Hash
        $observations += [pscustomobject]@{phase=$key; revision=$entry.commit; sha256=$hashes; sdk=$summary.sdk;
            command='pwsh -NoProfile -NonInteractive -File ./build.ps1 -Target Build -Profile x64 -ArtifactsDirectory <isolated output>'
            startedUtc=$summary.startedAt; endedUtc=$summary.finishedAt}
        Copy-Item -LiteralPath $summaries[0].FullName -Destination (Join-Path $proof "$key-summary.json")
        "CAIRO_$($key.ToUpperInvariant())_BIN=$bin" | Out-File -LiteralPath $env:GITHUB_ENV -Append -Encoding utf8
        Write-Host "Desktop pair build $key $($entry.commit) Common $($hashes['CairoDesktop.Common.dll'])"
    } finally {
        Pop-Location
    }
}
$observations|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $proof 'paired-builds.json')
if ($observations[0].sha256['ManagedShell.ShellFolders.dll'] -ne $observations[1].sha256['ManagedShell.ShellFolders.dll'] -or
    $observations[0].sha256['Cairo.xaml'] -ne $observations[1].sha256['Cairo.xaml'] -or
    $observations[0].sha256['CairoDesktop.Common.dll'] -eq $observations[1].sha256['CairoDesktop.Common.dll'] -or
    $observations[0].sdk -ne $observations[1].sdk) {
    throw 'Need two different production builds with the same dependencies, theme and SDK.'
}
