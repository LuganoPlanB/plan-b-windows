# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Directory
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_EVENT_NAME -cne 'push' -or
    $env:GITHUB_REPOSITORY -ine 'LuganoPlanB/windows' -or $env:GITHUB_REF -cne 'refs/heads/master' -or
    $env:GITHUB_SHA -cnotmatch '^[a-f0-9]{40}$') {
    throw 'Publication requires a master push in LuganoPlanB/windows.'
}
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw 'Invalid release tag.'
}
Import-Module "$PSScriptRoot/ReleaseManifest.psm1" -Force
$Directory = (Resolve-Path -LiteralPath $Directory).Path
$version = $Tag.Substring(1)
$installer = "plan-b-windows-$version-x64.exe"
$names = @($installer, 'release-manifest.json', 'sbom.cdx.json', 'SHA256SUMS')
$files = @(Get-ChildItem -LiteralPath $Directory -Force)
if ((Compare-Object $names $files.Name -CaseSensitive) -or
    @($files | Where-Object { $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) }).Count) {
    throw 'Unexpected release asset inventory.'
}

$manifest = Assert-ReleaseArtifacts $Directory
Assert-PublicRelease $manifest
if ($manifest.version -cne $version -or $manifest.source.revision -cne $env:GITHUB_SHA) {
    throw 'The downloaded installer does not match the release version and commit.'
}

# Reject a pre-existing tag so release creation cannot attach the tested
# installer to another commit. The publishing workflow serializes master runs.
$tagLookup = & gh api --silent "repos/$env:GITHUB_REPOSITORY/git/ref/tags/$Tag" 2>&1
$lookupExit = $LASTEXITCODE
if ($lookupExit -eq 0) { throw "Tag $Tag already exists." }
if (($tagLookup | Out-String) -notmatch 'HTTP 404') { throw "Unable to check whether $Tag already exists." }

$assets = @($names | ForEach-Object { Join-Path $Directory $_ })
& gh release create $Tag @assets --repo $env:GITHUB_REPOSITORY --target $env:GITHUB_SHA `
    --title "Plan B Windows $Tag" --generate-notes `
    --notes "Download $installer and verify it against SHA256SUMS. This installer is unsigned."
if ($LASTEXITCODE) { throw 'GitHub Release creation failed.' }
