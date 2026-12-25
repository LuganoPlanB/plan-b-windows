# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

Set-StrictMode -Version Latest

function Assert-HostedDesktopContext {
    param([hashtable]$Context, [string]$TrustedRepository, [string]$ReviewedHeadSha, [int]$ApprovedPullRequest, [string]$ApprovedHeadRef, [string]$ApprovedBaseRef, [switch]$ReviewedSystemTest)
    if (-not $ReviewedSystemTest) { throw 'Explicit reviewed system-test consent is required.' }
    if (-not $Context.Windows -or $Context.Actions -ne 'true' -or $Context.RunnerEnvironment -ne 'github-hosted' -or $Context.RunnerOS -ne 'Windows') {
        throw 'System actions require an ephemeral GitHub-hosted Windows job.'
    }
    if ($Context.RunnerArchitecture -ne 'X64' -or $Context.ProcessArchitecture -ne 'X64' -or $Context.ImageOS -ne 'win22') {
        throw 'Desktop system checks require the GitHub-hosted Windows Server 2022 AMD64 image.'
    }
    if ($TrustedRepository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$' -or
        $Context.Repository -ne $TrustedRepository -or $Context.HeadRepository -ne $TrustedRepository -or $Context.BaseRepository -ne $TrustedRepository) {
        throw 'Repository trust checks failed.'
    }
    if ($Context.EventName -ne 'pull_request' -or $Context.Draft -ne $true) { throw 'A reviewed same-repository draft PR is required.' }
    if ($ApprovedPullRequest -lt 1 -or $Context.PullRequest -ne $ApprovedPullRequest -or
        [string]::IsNullOrWhiteSpace($ApprovedHeadRef) -or $Context.HeadRef -ne $ApprovedHeadRef -or
        [string]::IsNullOrWhiteSpace($ApprovedBaseRef) -or $Context.BaseRef -ne $ApprovedBaseRef) { throw 'The explicitly approved PR and branch pair are required.' }
    if ($ReviewedHeadSha -notmatch '^[a-fA-F0-9]{40}$' -or $Context.HeadSha -ne $ReviewedHeadSha -or $Context.CheckoutSha -ne $ReviewedHeadSha) {
        throw 'The checked-out head must match the explicitly reviewed PR head.'
    }
    if ($Context.RunId -notmatch '^\d+$' -or $Context.RunAttempt -notmatch '^\d+$' -or
        [string]::IsNullOrWhiteSpace($Context.Job) -or [string]::IsNullOrWhiteSpace($Context.ImageOS) -or [string]::IsNullOrWhiteSpace($Context.ImageVersion)) {
        throw 'Hosted job identity or image metadata is missing.'
    }
    if ($Context.ToolsReady -ne $true) { throw 'Required hosted tools are unavailable.' }
}

function Assert-HostedDesktopObservation {
    param($Observation, [int]$Width, [int]$Height, [int]$Dpi, [int]$TextPercent, [switch]$RequireClearDesktop)
    if (-not $Observation.interactive -or -not $Observation.nonzeroSession -or $Observation.remoteSession -or
        -not $Observation.explorer -or -not $Observation.shell -or -not $Observation.taskbarVisible -or -not $Observation.taskbarUnoccluded -or $Observation.monitors -ne 1) {
        throw 'A normal local interactive Explorer desktop with one monitor and visible taskbar is required.'
    }
    if ($RequireClearDesktop -and -not $Observation.desktopUnoccluded) { throw 'An overlay still occludes the Explorer desktop.' }
    if ($Width -and ($Observation.width -ne $Width -or $Observation.height -ne $Height -or $Observation.displayDpi -ne $Dpi -or $Observation.textPercent -ne $TextPercent)) {
        throw 'Requested physical resolution, effective DPI or WinRT text scale was not observed.'
    }
}

function Assert-HostedOutputPath {
    param([string]$Workspace, [string]$OutputDirectory)
    $root = [IO.Path]::GetFullPath((Join-Path $Workspace 'artifacts/hosted-desktop'))
    $path = [IO.Path]::GetFullPath($OutputDirectory)
    if (-not $path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must be a fresh child of artifacts/hosted-desktop.' }
    if (Test-Path -LiteralPath $path) { throw 'Output directory already exists; never overwrite evidence.' }
    $ancestor = Split-Path $path -Parent
    while ($ancestor) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Output ancestors cannot be links.' }
        $ancestor = Split-Path $ancestor -Parent
    }
    $path
}

function Get-HostedComponentScenarios {
    param([ValidateSet('cold','stable')][string]$LoadMode, [switch]$IncludeCandidateCold, [switch]$HasComponentHost)
    if ($IncludeCandidateCold -and ($LoadMode -ne 'stable' -or -not $HasComponentHost)) { throw 'Candidate cold checks require stable component mode.' }
    [pscustomobject]@{ variant='before'; mode=$LoadMode }
    [pscustomobject]@{ variant='after'; mode=$LoadMode }
    if ($IncludeCandidateCold) { [pscustomobject]@{ variant='after'; mode='cold' } }
}

function Get-HostedMarkerName {
    param([string]$RunId)
    if ($RunId -notmatch '^\d+$') { throw 'A numeric hosted run identity is required.' }
    "PlanBHosted-$RunId.marker"
}

function Write-HostedMarker {
    param([ValidateSet('Create','Verify')][string]$Phase, [string]$Path)
    if (Test-Path -LiteralPath $Path) { throw 'Marker already exists on the expected fresh machine.' }
    if ($Phase -eq 'Create') {
        $stream = [IO.File]::Open($Path, [IO.FileMode]::CreateNew)
        try { $stream.WriteByte(1) } finally { $stream.Dispose() }
        if ((Get-Item -LiteralPath $Path).Length -ne 1) { throw 'Marker creation failed.' }
    }
    [pscustomobject]@{ id = [IO.Path]::GetFileName($Path); phase = $Phase; absentOnEntry = $true; created = ($Phase -eq 'Create') }
}

Export-ModuleMember -Function Assert-HostedDesktopContext, Assert-HostedDesktopObservation, Assert-HostedOutputPath, Get-HostedComponentScenarios, Get-HostedMarkerName, Write-HostedMarker
