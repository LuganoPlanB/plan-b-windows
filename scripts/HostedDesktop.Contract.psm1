Set-StrictMode -Version Latest

function Assert-HostedDesktopContext {
    param([hashtable]$Context, [string]$TrustedRepository, [string]$ReviewedHeadSha, [switch]$ReviewedSystemTest)
    if (-not $ReviewedSystemTest) { throw 'Explicit reviewed system-test consent is required.' }
    if (-not $Context.Windows -or $Context.Actions -ne 'true' -or $Context.RunnerEnvironment -ne 'github-hosted' -or $Context.RunnerOS -ne 'Windows') {
        throw 'System actions require an ephemeral GitHub-hosted Windows job.'
    }
    if ($TrustedRepository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$' -or
        $Context.Repository -ne $TrustedRepository -or $Context.HeadRepository -ne $TrustedRepository -or $Context.BaseRepository -ne $TrustedRepository) {
        throw 'Repository trust checks failed.'
    }
    if ($Context.EventName -ne 'pull_request' -or $Context.Draft -ne $true) { throw 'A reviewed same-repository draft PR is required.' }
    if ($ReviewedHeadSha -notmatch '^[a-fA-F0-9]{40}$' -or $Context.HeadSha -ne $ReviewedHeadSha -or $Context.CheckoutSha -ne $ReviewedHeadSha) {
        throw 'The checked-out head must match the explicitly reviewed PR head.'
    }
    if ($Context.RunId -notmatch '^\d+$' -or $Context.RunAttempt -notmatch '^\d+$' -or
        [string]::IsNullOrWhiteSpace($Context.Job) -or [string]::IsNullOrWhiteSpace($Context.ImageOS) -or [string]::IsNullOrWhiteSpace($Context.ImageVersion)) {
        throw 'Hosted job identity or image metadata is missing.'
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

function Write-HostedMarker {
    param([ValidateSet('Create','Verify')][string]$Phase, [string]$Path)
    if (Test-Path -LiteralPath $Path) { throw 'Marker already exists on the expected fresh machine.' }
    if ($Phase -eq 'Create') {
        $stream = [IO.File]::Open($Path, [IO.FileMode]::CreateNew)
        try { $stream.WriteByte(1) } finally { $stream.Dispose() }
        if ((Get-Item -LiteralPath $Path).Length -ne 1) { throw 'Marker creation failed.' }
    }
    [pscustomobject]@{ phase = $Phase; absentOnEntry = $true; created = ($Phase -eq 'Create') }
}

Export-ModuleMember -Function Assert-HostedDesktopContext, Assert-HostedOutputPath, Write-HostedMarker
